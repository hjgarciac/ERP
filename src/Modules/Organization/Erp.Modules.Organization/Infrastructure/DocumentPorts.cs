using System.Data.Common;
using Erp.BuildingBlocks.Persistence;
using Erp.Documents.Issuing;
using Erp.Documents.Model;
using Erp.Documents.Taxes;
using Erp.Modules.Organization.Contracts;
using Erp.Rules;
using Erp.SharedKernel.Results;
using Microsoft.EntityFrameworkCore;

namespace Erp.Modules.Organization.Infrastructure;

/// <summary>Consecutivos del motor de documentos sobre el servicio de numeración del módulo.</summary>
internal sealed class DocumentNumbering(INumberingService numbering) : IDocumentNumbering
{
    public async Task<Result<NumberingChoice>> SelectAsync(
        string documentType, Guid branchId, string? pointOfSale, CancellationToken cancellationToken)
    {
        var selected = await numbering.SelectAsync(new NumberingRequest(documentType, branchId, pointOfSale), cancellationToken);
        return selected.IsFailure
            ? Result.Failure<NumberingChoice>(selected.Error)
            : Result.Success(new NumberingChoice(selected.Value.SeriesId, selected.Value.RuleSetId));
    }

    public async Task<Result<AssignedNumber>> NextAsync(
        NumberingChoice choice, DbTransaction transaction, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(choice);
        var next = await numbering.NextAsync(choice.SeriesId, transaction, cancellationToken);
        return next.IsFailure
            ? Result.Failure<AssignedNumber>(next.Error)
            : Result.Success(new AssignedNumber(next.Value.SeriesId, next.Value.Prefix, next.Value.Number, next.Value.IssuedOn, choice.RuleSetId)
            {
                Text = next.Value.Text,
            });
    }
}

/// <summary>Municipio de la sucursal que emite, para las reglas de impuestos locales; ausente si no se ha indicado.</summary>
internal sealed class BranchTaxAttributes(OrganizationDbContext db) : ITaxAttributeSource
{
    public async Task AddAttributesAsync(TaxRequest request, IDictionary<string, RuleValue> attributes, CancellationToken cancellationToken)
    {
        var code = await db.ReadInTenantAsync(
            ct => db.Branches.Where(b => b.Id == request.Document.BranchId).Select(b => b.MunicipalityCode).FirstOrDefaultAsync(ct),
            cancellationToken);
        if (code is not null)
        {
            attributes[TaxRules.BranchMunicipality] = RuleValue.From(code);
        }
    }
}

/// <summary>
/// Fecha y hora local de la sucursal según su zona horaria IANA. La convierte PostgreSQL, igual que la numeración: los hosts
/// corren con globalización invariante y la base es quien validó la zona.
/// </summary>
internal sealed class BranchCalendar(OrganizationDbContext db, TimeProvider clock) : IBranchCalendar
{
    public async Task<BranchNow?> NowAsync(Guid branchId, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var local = await db.ReadInTenantAsync(
            ct => db.Database
                .SqlQuery<DateTime>($"""SELECT ({now} AT TIME ZONE b.time_zone) AS "Value" FROM organization.branch AS b WHERE b.id = {branchId}""")
                .Select(v => (DateTime?)v)
                .FirstOrDefaultAsync(ct),
            cancellationToken);
        return local is { } value ? new BranchNow(DateOnly.FromDateTime(value), TimeOnly.FromDateTime(value)) : null;
    }
}
