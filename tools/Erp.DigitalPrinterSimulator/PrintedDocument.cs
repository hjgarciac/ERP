namespace Erp.DigitalPrinterSimulator;

/// <summary>Lo que se lee de un documento que llega.</summary>
internal sealed record IncomingDocument(
    string? Type, string? Number, IncomingParty? Issuer, IncomingParty? Customer, IReadOnlyList<IncomingReference>? Corrects,
    IReadOnlyList<IncomingLine>? Lines, IReadOnlyList<IncomingAmounts>? Amounts);

/// <param name="Rif">El de quien emite.</param>
/// <param name="Id">El del cliente, de cualquier tipo.</param>
internal sealed record IncomingParty(string? Rif, string? Id, string? Name);

internal sealed record IncomingReference(string? Number, string? ControlNumber);

internal sealed record IncomingLine(decimal Net);

/// <summary>Los totales en una moneda; el primero es el de la moneda del documento.</summary>
internal sealed record IncomingAmounts(string? Currency, decimal Net, decimal Rounding, decimal Total, IReadOnlyList<IncomingTax>? Taxes);

internal sealed record IncomingTax(decimal Amount);

/// <summary>Documento que la imprenta ya recibió.</summary>
internal sealed record PrintedDocument(
    Guid Id, string Issuer, string Type, string Number, string Customer, string Total, DateTimeOffset ReceivedAt)
{
    /// <summary><c>null</c> hasta que pasa la demora.</summary>
    public string? ControlNumber { get; set; }

    public DateTimeOffset? AssignedAt { get; set; }
}

/// <summary>Lo que contesta la imprenta a un envío.</summary>
internal enum Verdict
{
    Received,

    /// <summary>No le toca: falta uno anterior.</summary>
    OutOfOrder,
    Rejected,
}

internal sealed record PrinterReply(Verdict Verdict, PrintedDocument? Document, params string[] Messages);
