using Erp.BuildingBlocks.Accounting;
using Erp.BuildingBlocks.Persistence;
using Erp.Modules.Receivables.Application;
using Erp.Modules.Receivables.Contracts;
using Erp.Modules.Receivables.Domain;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Receivables.Infrastructure;

/// <summary>
/// Asientos de cartera: recibos y egresos (caja o banco contra el tercero), impuestos sobre pagos, diferencia en cambio realizada
/// al aplicar (y su reverso al desaplicar), la no realizada de las revaluaciones (y su reverso) y, de las cajas, las entradas y
/// salidas que no son cobros y las diferencias de cada arqueo.
/// </summary>
internal sealed class ReceivablesAccountingSource(ReceivablesDbContext db) : IAccountingMovementSource
{
    public string Source => ReceivablesNames.Module;

    public Task<IReadOnlyList<AccountingMovement>> ListAsync(Guid companyId, DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync<IReadOnlyList<AccountingMovement>>(
            async ct =>
            {
                var result = new List<AccountingMovement>();
                await PaymentsAsync(result, companyId, from, to, ct);
                await WithholdingsAsync(result, companyId, from, to, ct);
                await AllocationsAsync(result, companyId, from, to, ct);
                await RevaluationsAsync(result, companyId, from, to, ct);
                await CashMovementsAsync(result, companyId, from, to, ct);
                await CashDifferencesAsync(result, companyId, from, to, ct);
                return result;
            },
            cancellationToken);

    private async Task PaymentsAsync(List<AccountingMovement> result, Guid companyId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var payments = await db.Payments.AsNoTracking()
            .Where(p => p.CompanyId == companyId && p.PaymentDate >= from && p.PaymentDate <= to).ToListAsync(ct);
        var ids = payments.Select(p => p.Id).ToList();
        var lines = (await db.PaymentLines.AsNoTracking().Where(l => ids.Contains(l.PaymentId)).ToListAsync(ct)).ToLookup(l => l.PaymentId);
        var taxes = (await db.PaymentTaxes.AsNoTracking().Where(t => ids.Contains(t.PaymentId)).ToListAsync(ct)).ToLookup(t => t.PaymentId);
        foreach (var payment in payments)
        {
            var type = ReceivablesNames.DocumentType(payment.Kind);
            var side = ReceivablesNames.SideOf(payment.Kind);

            // Recibo: entra a caja (débito) y baja lo que el cliente debe. Egreso: al revés.
            var sign = payment.Kind == PaymentKind.Receipt ? 1m : -1m;
            AccountingMovement Line(string category, decimal baseAmount, string currency, decimal amount, decimal rate, string? text = null) =>
                AccountingMovement.Of(
                    payment.PaymentDate, Source, type, payment.Id, payment.NumberText, payment.PartyId, category, baseAmount, currency, amount, rate, text);

            foreach (var line in lines[payment.Id].OrderBy(l => l.LineNumber))
            {
                var lineRate = line.Amount == 0 ? 0m : decimal.Round(line.BaseAmount / line.Amount, 10);
                result.Add(Line(ReceivablesCategories.Treasury(line.Method, line.Currency), sign * line.BaseAmount, line.Currency, sign * line.Amount, lineRate, line.Reference));
            }

            result.Add(Line(ReceivablesCategories.Party(side), -sign * payment.BaseAmount, payment.Currency, -sign * payment.Amount, payment.Rate));

            // TODO-LEGAL: quién soporta el impuesto sobre el pago y contra qué cuenta va lo define el paquete de país. Aquí: en un
            // recibo se cobra además del pago y queda por pagar; en un egreso lo paga la empresa. La cuenta sale del mapeo.
            foreach (var tax in taxes[payment.Id])
            {
                var line = lines[payment.Id].Single(l => l.Id == tax.LineId);
                var taxRate = tax.Amount == 0 ? 0m : decimal.Round(tax.BaseAmount / tax.Amount, 10);
                result.Add(Line(ReceivablesCategories.Treasury(line.Method, line.Currency), sign * tax.BaseAmount, line.Currency, sign * tax.Amount, taxRate, tax.TaxCode));
                result.Add(Line(ReceivablesCategories.PaymentTax(tax.TaxCode), -sign * tax.BaseAmount, line.Currency, -sign * tax.Amount, taxRate, tax.TaxCode));
            }
        }
    }

    /// <summary>Lo que retuvo un cliente baja lo que debe y queda a favor de la empresa; anular el comprobante lo devuelve en su fecha.</summary>
    private async Task WithholdingsAsync(List<AccountingMovement> result, Guid companyId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var withholdings = await db.Withholdings.AsNoTracking()
            .Where(w => w.CompanyId == companyId
                && ((w.PostingDate >= from && w.PostingDate <= to) || (w.VoidedOn != null && w.VoidedOn >= from && w.VoidedOn <= to)))
            .ToListAsync(ct);
        foreach (var withholding in withholdings)
        {
            if (withholding.PostingDate >= from && withholding.PostingDate <= to)
            {
                Add(withholding, withholding.PostingDate, withholding.Amount, ReceivablesNames.WithholdingReceived, withholding.Id);
            }

            if (withholding.VoidedOn is { } voided && voided >= from && voided <= to)
            {
                Add(withholding, voided, -withholding.Amount, ReceivablesNames.WithholdingReceived + ".reversal", ReversalId(withholding.Id));
            }
        }

        void Add(WithholdingReceived w, DateOnly date, decimal amount, string type, Guid id)
        {
            result.Add(AccountingMovement.Of(
                date, Source, type, id, w.Number, w.PartyId, ReceivablesCategories.WithholdingReceived(w.TaxCode), amount, w.Currency, amount, 1m, w.TaxCode));
            result.Add(AccountingMovement.Of(
                date, Source, type, id, w.Number, w.PartyId, ReceivablesCategories.Customer, -amount, w.Currency, -amount, 1m, w.TaxCode));
        }
    }

    /// <summary>
    /// La diferencia realizada ajusta el saldo del tercero: lo que se canceló en libros (base del cargo) frente a lo que valía el
    /// abono (su base). Ganancia = débito al tercero y crédito al ingreso; pérdida al revés. Desaplicar lo devuelve en su fecha.
    /// </summary>
    private async Task AllocationsAsync(List<AccountingMovement> result, Guid companyId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var allocations = await db.Allocations.AsNoTracking()
            .Where(a => a.CompanyId == companyId && a.FxDifference != 0
                && ((a.AppliedOn >= from && a.AppliedOn <= to) || (a.ReversedOn != null && a.ReversedOn >= from && a.ReversedOn <= to)))
            .ToListAsync(ct);
        var chargeIds = allocations.Select(a => a.ChargeItemId).Distinct().ToList();
        var charges = await db.Items.AsNoTracking().Where(i => chargeIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        foreach (var allocation in allocations)
        {
            var charge = charges[allocation.ChargeItemId];
            if (allocation.AppliedOn >= from && allocation.AppliedOn <= to)
            {
                Add(allocation, charge, allocation.AppliedOn, allocation.FxDifference, ReceivablesNames.Application);
            }

            if (allocation.ReversedOn is { } reversed && reversed >= from && reversed <= to)
            {
                Add(allocation, charge, reversed, -allocation.FxDifference, ReceivablesNames.Application + ".reversal");
            }
        }

        void Add(Allocation allocation, OpenItem charge, DateOnly date, decimal difference, string type)
        {
            var id = type == ReceivablesNames.Application ? allocation.Id : ReversalId(allocation.Id);
            var category = difference > 0 ? ReceivablesCategories.RealizedGain : ReceivablesCategories.RealizedLoss;
            result.Add(AccountingMovement.Of(
                date, Source, type, id, charge.Number, allocation.PartyId, ReceivablesCategories.Party(allocation.Side), difference,
                charge.Currency, 0m, 0m, charge.Number));
            result.Add(AccountingMovement.Of(
                date, Source, type, id, charge.Number, allocation.PartyId, category, -difference, charge.Currency, 0m, 0m, charge.Number));
        }
    }

    /// <summary>La diferencia no realizada va al tercero y al resultado; su reverso, al día siguiente, la deshace.</summary>
    private async Task RevaluationsAsync(List<AccountingMovement> result, Guid companyId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var revaluations = await db.Revaluations.AsNoTracking()
            .Where(r => r.CompanyId == companyId && r.PostingDate >= from && r.PostingDate <= to).ToListAsync(ct);
        var ids = revaluations.Select(r => r.Id).ToList();
        var lines = (await db.RevaluationLines.AsNoTracking().Where(l => ids.Contains(l.RevaluationId) && l.Difference != 0).ToListAsync(ct))
            .ToLookup(l => l.RevaluationId);
        foreach (var revaluation in revaluations)
        {
            var type = revaluation.IsReversal ? ReceivablesNames.RevaluationReversal : ReceivablesNames.Revaluation;
            foreach (var line in lines[revaluation.Id])
            {
                var category = line.Difference > 0 ? ReceivablesCategories.UnrealizedGain : ReceivablesCategories.UnrealizedLoss;
                result.Add(AccountingMovement.Of(
                    revaluation.PostingDate, Source, type, revaluation.Id, null, line.PartyId, ReceivablesCategories.Party(line.Side),
                    line.Difference, line.Currency, 0m, line.Rate));
                result.Add(AccountingMovement.Of(
                    revaluation.PostingDate, Source, type, revaluation.Id, null, line.PartyId, category, -line.Difference, line.Currency, 0m, line.Rate));
            }
        }
    }

    /// <summary>
    /// <c>treasury.cash</c> es todo el efectivo de la empresa, esté en un cajón o en la caja fuerte. Por eso la base de apertura, su
    /// reposición y la entrega al cerrar no generan asiento: ese dinero solo cambia de sitio.
    /// </summary>
    private async Task CashMovementsAsync(List<AccountingMovement> result, Guid companyId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var movements = await (from movement in db.CashMovements.AsNoTracking()
                               join session in db.CashSessions on movement.SessionId equals session.Id
                               join register in db.CashRegisters on session.RegisterId equals register.Id
                               where session.CompanyId == companyId && movement.PostingDate >= @from && movement.PostingDate <= to
                                   && movement.Kind != CashMovementKind.Opening && movement.Concept != CashConcepts.Replenishment
                               select new { Movement = movement, register.Code }).ToListAsync(ct);
        foreach (var (movement, code) in movements.Select(m => (m.Movement, m.Code)))
        {
            var sign = movement.Kind == CashMovementKind.Out ? -1m : 1m;
            AddCash(
                result, movement.PostingDate, ReceivablesNames.CashMovement, movement.Id, code,
                ReceivablesCategories.CashMovement(movement.Kind, movement.Concept, movement.Currency),
                sign * movement.BaseAmount, movement.Currency, sign * movement.Amount, movement.Rate, movement.Note);
        }
    }

    /// <summary>
    /// Sobrantes y faltantes, el día en que se contó y sin esperar la revisión: el efectivo ya no cuadra desde entonces. Si la revisión
    /// decide otra cosa (cobrárselo a alguien), se reclasifica en la contabilidad.
    /// </summary>
    private async Task CashDifferencesAsync(List<AccountingMovement> result, Guid companyId, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var counts = await (from count in db.CashCounts.AsNoTracking()
                            join session in db.CashSessions on count.SessionId equals session.Id
                            join register in db.CashRegisters on session.RegisterId equals register.Id
                            where session.CompanyId == companyId && session.ClosedOn >= @from && session.ClosedOn <= to && count.Difference != 0
                            select new { Count = count, session.ClosedOn, session.ClosingNote, register.Code }).ToListAsync(ct);
        foreach (var row in counts)
        {
            AddCash(
                result, row.ClosedOn!.Value, ReceivablesNames.CashSession, row.Count.SessionId, row.Code,
                ReceivablesCategories.CashDifference(row.Count.Difference, row.Count.Currency),
                row.Count.DifferenceBase, row.Count.Currency, row.Count.Difference, row.Count.Rate, row.ClosingNote);
        }
    }

    /// <summary>El efectivo que entra (positivo) o sale y su contrapartida.</summary>
    private void AddCash(
        List<AccountingMovement> result, DateOnly date, string type, Guid id, string number, string category, decimal baseAmount,
        string currency, decimal amount, decimal rate, string? text)
    {
        result.Add(AccountingMovement.Of(
            date, Source, type, id, number, null, ReceivablesCategories.Treasury(PaymentMethods.Cash, currency), baseAmount, currency, amount, rate, text));
        result.Add(AccountingMovement.Of(date, Source, type, id, number, null, category, -baseAmount, currency, -amount, rate, text));
    }

    /// <summary>Id estable del asiento del reverso de una aplicación o de un comprobante (distinto del de su asiento).</summary>
    private static Guid ReversalId(Guid id)
    {
        var bytes = id.ToByteArray();
        bytes[^1] ^= 0xFF;
        return new Guid(bytes);
    }
}

/// <summary>Formatos de exportación guardados.</summary>
internal sealed class ExportLayouts(ReceivablesDbContext db)
{
    public Task<List<ExportLayout>> ListAsync(CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(ct => db.Layouts.AsNoTracking().OrderBy(l => l.Code).ToListAsync(ct), cancellationToken);

    public Task<ExportLayout?> FindAsync(string code, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(ct => db.Layouts.AsNoTracking().FirstOrDefaultAsync(l => l.Code == code, ct), cancellationToken);

    /// <summary>Crea o reemplaza el formato con ese código.</summary>
    public Task<ExportLayout> SaveAsync(string code, string name, ExportSpec spec, CancellationToken cancellationToken) =>
        db.ExecuteInTenantTransactionAsync(
            async ct =>
            {
                var layout = await db.Layouts.FirstOrDefaultAsync(l => l.Code == code, ct);
                if (layout is null)
                {
                    layout = ExportLayout.Create(code);
                    db.Layouts.Add(layout);
                }

                layout.Change(
                    name, spec.Delimiter, spec.DateFormat, spec.DecimalSeparator, spec.IncludeHeader, ExportSpec.Write(spec.Columns),
                    ExportSpec.Write(spec.Accounts));
                await db.SaveChangesAsync(ct);
                return layout;
            },
            cancellationToken);
}
