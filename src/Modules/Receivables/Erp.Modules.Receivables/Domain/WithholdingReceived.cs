using Erp.SharedKernel.Domain;

namespace Erp.Modules.Receivables.Domain;

/// <summary>
/// Comprobante que entrega un cliente por lo que nos retuvo al pagar. Lo retenido abona sus facturas como un pago, pero sin dinero: queda a
/// favor nuestro ante el fisco. Va en la moneda de la empresa (ADR-0040). Solo cambia para anularse.
/// </summary>
public sealed class WithholdingReceived : TenantOwnedEntity<Guid>
{
    public const int NumberMaxLength = 30;
    public const int NotesMaxLength = 1000;
    public const int ReasonMaxLength = 500;

    private WithholdingReceived(Guid id)
        : base(id)
    {
    }

    public Guid CompanyId { get; private set; }

    public Guid BranchId { get; private set; }

    /// <summary>El cliente que retuvo.</summary>
    public Guid PartyId { get; private set; }

    public string TaxCode { get; private set; } = string.Empty;

    /// <summary>El que le puso el cliente.</summary>
    public string Number { get; private set; } = string.Empty;

    /// <summary>Fecha que trae el comprobante.</summary>
    public DateOnly CertificateDate { get; private set; }

    /// <summary>Día en que se registró: con ella abona la cartera y va a contabilidad.</summary>
    public DateOnly PostingDate { get; private set; }

    /// <summary>Moneda de la empresa.</summary>
    public string Currency { get; private set; } = string.Empty;

    /// <summary>Lo retenido: la suma de sus líneas.</summary>
    public decimal Amount { get; private set; }

    /// <summary>Partida de abono que deja en la cartera del cliente.</summary>
    public Guid OpenItemId { get; private set; }

    public string? Notes { get; private set; }

    public DateOnly? VoidedOn { get; private set; }

    public DateTimeOffset? VoidedAt { get; private set; }

    public Guid? VoidedBy { get; private set; }

    public string? VoidReason { get; private set; }

    public bool IsVoided => VoidedAt is not null;

    public static WithholdingReceived Create(
        Guid id, Guid companyId, Guid branchId, Guid partyId, string taxCode, string number, DateOnly certificateDate, DateOnly postingDate,
        string currency, decimal amount, Guid openItemId, string? notes) =>
        new(id)
        {
            CompanyId = companyId,
            BranchId = branchId,
            PartyId = partyId,
            TaxCode = taxCode,
            Number = number,
            CertificateDate = certificateDate,
            PostingDate = postingDate,
            Currency = currency,
            Amount = amount,
            OpenItemId = openItemId,
            Notes = notes,
        };

    public void Void(DateOnly on, DateTimeOffset at, Guid by, string reason) =>
        (VoidedOn, VoidedAt, VoidedBy, VoidReason) = (on, at, by, reason);
}

/// <summary>Lo retenido sobre una factura o nota débito del cliente, tal como lo dice el comprobante.</summary>
public sealed class WithholdingReceivedLine : TenantOwnedEntity<Guid>
{
    private WithholdingReceivedLine(Guid id)
        : base(id)
    {
    }

    public Guid WithholdingId { get; private set; }

    public int LineNumber { get; private set; }

    /// <summary>La partida de la factura.</summary>
    public Guid OpenItemId { get; private set; }

    /// <summary>Sobre qué se retuvo.</summary>
    public decimal TaxBase { get; private set; }

    public decimal Amount { get; private set; }

    public static WithholdingReceivedLine Create(Guid withholdingId, int lineNumber, Guid openItemId, decimal taxBase, decimal amount) =>
        new(Guid.CreateVersion7())
        {
            WithholdingId = withholdingId, LineNumber = lineNumber, OpenItemId = openItemId, TaxBase = taxBase, Amount = amount,
        };
}
