using Erp.Documents.Calculation;
using Erp.Documents.States;
using Erp.Documents.Taxes;
using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Documents.Model;

/// <summary>Encabezado de un documento en borrador.</summary>
/// <param name="CompanyId">Empresa que lo emite.</param>
/// <param name="BranchId">Sucursal que lo emite (de ella salen la serie y la zona horaria).</param>
/// <param name="CurrencyCode">Moneda del documento (ISO 4217).</param>
/// <param name="BaseCurrencyCode">Moneda de la empresa, en la que se contabiliza.</param>
public sealed record DocumentHeader(Guid CompanyId, Guid BranchId, string CurrencyCode, string BaseCurrencyCode)
{
    public Guid? PartyId { get; init; }

    /// <summary>Fecha del documento; <c>null</c> = la de emisión en la zona de la sucursal.</summary>
    public DateOnly? DocumentDate { get; init; }

    /// <summary>Fecha contable; <c>null</c> = la del documento.</summary>
    public DateOnly? PostingDate { get; init; }

    /// <summary>Punto de venta, si lo hay (lo usan las reglas de numeración).</summary>
    public string? PointOfSale { get; init; }

    /// <summary>Moneda de referencia del escenario bimonetario (p. ej. precios en divisa y documento en moneda legal).</summary>
    public string? ReferenceCurrencyCode { get; init; }

    public string? Notes { get; init; }

    /// <summary>Campos propios del país o del tenant (objeto JSON validado por el esquema del paquete).</summary>
    public string Ext { get; init; } = "{}";
}

/// <summary>Tasa fijada en el documento.</summary>
/// <param name="Rate">Unidades de la moneda de destino por una de la de origen.</param>
/// <param name="RateId">Tasa registrada que se usó; <c>null</c> si es la misma moneda o se digitó.</param>
/// <param name="RateType">Tipo de tasa (oficial, comercial...).</param>
/// <param name="Source">De dónde salió: <see cref="RateSources"/>.</param>
/// <param name="ValueDate">Fecha valor de la tasa.</param>
public sealed record FixedRate(decimal Rate, Guid? RateId, string RateType, string Source, DateOnly? ValueDate)
{
    public static FixedRate Same(string rateType) => new(1m, null, rateType, RateSources.SameCurrency, null);
}

public static class RateSources
{
    public const string SameCurrency = "same_currency";

    /// <summary>De la tabla de tasas del tenant.</summary>
    public const string Table = "table";

    /// <summary>Digitada por el usuario con permiso.</summary>
    public const string Manual = "manual";
}

/// <summary>Consecutivo asignado al emitir.</summary>
public sealed record AssignedNumber(Guid SeriesId, string Prefix, long Number, DateOnly IssuedOn, Guid? NumberingRuleSetId)
{
    /// <summary>Como se imprime; quien numera puede darlo con otro formato.</summary>
    public string Text { get; init; } = Prefix + Number.ToString(System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>
/// Documento comercial genérico (cotización, pedido, factura, recepción, nota...). Lo que es propio de un módulo o país va en
/// <see cref="Ext"/> o en tablas del módulo. Mientras es borrador se edita; al emitirse queda numerado, calculado, con la tasa
/// y la versión de las reglas fijadas, e INMUTABLE: se corrige con otro documento. La base de datos también lo impide.
/// </summary>
public sealed class Document : TenantOwnedEntity<Guid>
{
    public const int NotesMaxLength = 1000;
    public const int ReasonMaxLength = 500;
    public const int PointOfSaleMaxLength = 30;

    private readonly List<DocumentLine> _lines = [];
    private readonly List<DocumentTax> _taxes = [];

    private Document(Guid id)
        : base(id)
    {
    }

    public string DocumentType { get; private set; } = string.Empty;

    public Guid CompanyId { get; private set; }

    public Guid BranchId { get; private set; }

    public Guid? PartyId { get; private set; }

    public string? PointOfSale { get; private set; }

    public DateOnly? DocumentDate { get; private set; }

    public DateOnly? PostingDate { get; private set; }

    public string? Notes { get; private set; }

    public Guid? SeriesId { get; private set; }

    public string? NumberPrefix { get; private set; }

    public long? Number { get; private set; }

    /// <summary>Como se imprime: prefijo y número.</summary>
    public string? NumberText { get; private set; }

    public Guid? NumberingRuleSetId { get; private set; }

    public string CurrencyCode { get; private set; } = string.Empty;

    public string BaseCurrencyCode { get; private set; } = string.Empty;

    /// <summary>Unidades de la moneda de la empresa por una del documento (1 si es la misma).</summary>
    public decimal ExchangeRate { get; private set; } = 1m;

    public Guid? ExchangeRateId { get; private set; }

    public string? ExchangeRateType { get; private set; }

    public string? ExchangeRateSource { get; private set; }

    public DateOnly? ExchangeRateDate { get; private set; }

    public string? ReferenceCurrencyCode { get; private set; }

    /// <summary>Unidades de la moneda del documento por una de la de referencia.</summary>
    public decimal? ReferenceRate { get; private set; }

    public Guid? ReferenceRateId { get; private set; }

    public decimal Subtotal { get; private set; }

    public decimal DiscountTotal { get; private set; }

    public decimal NetTotal { get; private set; }

    public decimal TaxTotal { get; private set; }

    public decimal WithholdingTotal { get; private set; }

    /// <summary>Importe de la línea técnica de redondeo (0 si no hay).</summary>
    public decimal RoundingAdjustment { get; private set; }

    /// <summary>Total del documento: la suma de todas sus líneas, incluida la técnica.</summary>
    public decimal Total { get; private set; }

    /// <summary>Lo que se cobra o se paga: el total menos las retenciones.</summary>
    public decimal PayableTotal { get; private set; }

    /// <summary>Total en la moneda de la empresa, con la tasa fijada.</summary>
    public decimal BaseTotal { get; private set; }

    /// <summary>Total en la moneda de referencia, si la hay.</summary>
    public decimal? ReferenceTotal { get; private set; }

    public RoundingScope RoundingScope { get; private set; }

    /// <summary>Estado del ciclo de vida (<see cref="DocumentStates"/> o uno agregado por configuración).</summary>
    public string Status { get; private set; } = DocumentStates.Draft;

    /// <summary>Estado ante el organismo fiscal; lo define el paquete de país.</summary>
    public string FiscalStatus { get; private set; } = DocumentStates.FiscalNone;

    /// <summary>Motivo del último cambio de estado que lo pidió (anulación, rechazo...).</summary>
    public string? StatusReason { get; private set; }

    public DateTimeOffset? IssuedAt { get; private set; }

    public Guid? IssuedBy { get; private set; }

    public DateTimeOffset? VoidedAt { get; private set; }

    /// <summary>Versión de las reglas de impuestos con que se calculó: recalcular con ella da lo mismo.</summary>
    public Guid? TaxRuleSetId { get; private set; }

    public int? TaxRuleSetVersion { get; private set; }

    /// <summary>
    /// Con cuánto se valoraron las unidades ligadas a una tasa de cambio que usaron esas reglas; <c>null</c> si ninguna. Forma parte de la
    /// versión: sin él, recalcular con la tasa de otro día daría otra cosa.
    /// </summary>
    public IReadOnlyList<TaxUnitValue>? TaxUnitValues { get; private set; }

    public string Ext { get; private set; } = "{}";

    /// <summary>Dónde quedó el PDF en el almacenamiento de objetos, cuando el worker lo genere.</summary>
    public string? PdfObjectKey { get; private set; }

    public DateTimeOffset? PdfGeneratedAt { get; private set; }

    public IReadOnlyList<DocumentLine> Lines => _lines;

    public IReadOnlyList<DocumentTax> Taxes => _taxes;

    /// <summary>Solo un borrador se edita; emitido ya no cambia más que de estado.</summary>
    public bool IsEditable => IssuedAt is null;

    public bool IsVoided => VoidedAt is not null;

    public static Result<Document> CreateDraft(DocumentTypeDefinition type, DocumentHeader header)
    {
        ArgumentNullException.ThrowIfNull(type);
        var document = new Document(Guid.CreateVersion7())
        {
            DocumentType = type.Code,
            Status = type.Lifecycle.Initial,
            FiscalStatus = type.Fiscal.Initial,
            RoundingScope = type.RoundingScope,
            ExchangeRateType = type.RateType,
        };
        var set = document.SetHeader(header);
        return set.IsSuccess ? Result.Success(document) : Result.Failure<Document>(set.Error);
    }

    public Result UpdateHeader(DocumentHeader header) => Editable() is { } error ? Result.Failure(error) : SetHeader(header);

    public Result<DocumentLine> AddLine(DocumentLineData data)
    {
        if (Editable() is { } error)
        {
            return Result.Failure<DocumentLine>(error);
        }

        var line = DocumentLine.Create(Id, _lines.Count(l => l.Kind == DocumentLineKind.Item) + 1, data);
        if (line.IsSuccess)
        {
            _lines.Add(line.Value);
            RenumberLines();
        }

        return line;
    }

    public Result UpdateLine(Guid lineId, DocumentLineData data)
    {
        if (Editable() is { } error)
        {
            return Result.Failure(error);
        }

        return _lines.Find(l => l.Id == lineId) is { } line ? line.Update(data) : Result.Failure(DocumentErrors.LineNotFound);
    }

    public Result RemoveLine(Guid lineId)
    {
        if (Editable() is { } error)
        {
            return Result.Failure(error);
        }

        var line = _lines.Find(l => l.Id == lineId);
        if (line is null)
        {
            return Result.Failure(DocumentErrors.LineNotFound);
        }

        if (line.Kind == DocumentLineKind.RoundingAdjustment)
        {
            return Result.Failure(DocumentErrors.TechnicalLine);
        }

        _lines.Remove(line);
        RenumberLines();
        return Result.Success();
    }

    public Result SetExt(string ext)
    {
        if (Editable() is { } error)
        {
            return Result.Failure(error);
        }

        if (!Json.IsObject(ext))
        {
            return Result.Failure(DocumentErrors.ExtInvalid);
        }

        Ext = ext;
        return Result.Success();
    }

    /// <summary>Fija la tasa antes de emitir (cuando el tipo la fija al cotizar, por ejemplo). Después de fijada no cambia.</summary>
    public Result FixRate(FixedRate rate)
    {
        ArgumentNullException.ThrowIfNull(rate);
        if (Editable() is { } error)
        {
            return Result.Failure(error);
        }

        if (IsRateFixed)
        {
            return Result.Failure(DocumentErrors.RateAlreadyFixed);
        }

        if (rate.Rate <= 0 || !Decimals.Fit(rate.Rate, 10))
        {
            return Result.Failure(DocumentErrors.RateInvalid);
        }

        (ExchangeRate, ExchangeRateId, ExchangeRateType, ExchangeRateSource, ExchangeRateDate) =
            (rate.Rate, rate.RateId, rate.RateType, rate.Source, rate.ValueDate);
        return Result.Success();
    }

    /// <summary>Tasa de la moneda de referencia (documento por cada unidad de referencia).</summary>
    public Result FixReferenceRate(FixedRate rate)
    {
        ArgumentNullException.ThrowIfNull(rate);
        if (Editable() is { } error)
        {
            return Result.Failure(error);
        }

        if (ReferenceCurrencyCode is null || ReferenceRate is not null)
        {
            return Result.Failure(DocumentErrors.RateAlreadyFixed);
        }

        if (rate.Rate <= 0 || !Decimals.Fit(rate.Rate, 10))
        {
            return Result.Failure(DocumentErrors.RateInvalid);
        }

        (ReferenceRate, ReferenceRateId) = (rate.Rate, rate.RateId);
        return Result.Success();
    }

    public bool IsRateFixed => ExchangeRateSource is not null;

    /// <summary>Pone los importes que dio el cálculo. Solo en borrador: un documento emitido conserva los suyos.</summary>
    internal Result ApplyCalculation(DocumentCalculationResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (Editable() is { } error)
        {
            return Result.Failure(error);
        }

        var items = _lines.Where(l => l.Kind == DocumentLineKind.Item).OrderBy(l => l.LineNumber).ToList();
        if (result.Lines.Count != items.Count)
        {
            return Result.Failure(DocumentErrors.CalculationInconsistent);
        }

        foreach (var (line, amounts) in items.Zip(result.Lines))
        {
            line.ApplyAmounts(amounts);
        }

        _lines.RemoveAll(l => l.Kind == DocumentLineKind.RoundingAdjustment);
        if (result.RoundingAdjustment != 0)
        {
            _lines.Add(DocumentLine.RoundingAdjustment(Id, items.Count + 1, result.RoundingAdjustment, "documents.rounding_adjustment"));
        }

        Rows.Update(_taxes, result.Taxes, (row, tax) => row.Has(tax, result.TaxRuleSetId), tax => DocumentTax.Create(Id, tax, result.TaxRuleSetId));
        (Subtotal, DiscountTotal, NetTotal, TaxTotal, WithholdingTotal, RoundingAdjustment, Total, PayableTotal) = (
            result.Subtotal, result.DiscountTotal, result.NetTotal, result.TaxTotal, result.WithholdingTotal,
            result.RoundingAdjustment, result.Total, result.Total - result.WithholdingTotal);
        (BaseTotal, ReferenceTotal) = (result.BaseTotal, result.ReferenceTotal);
        (TaxRuleSetId, TaxRuleSetVersion, RoundingScope) = (result.TaxRuleSetId, result.TaxRuleSetVersion, result.RoundingScope);
        TaxUnitValues = result.TaxUnitValues.Count == 0 ? null : result.TaxUnitValues;
        return Result.Success();
    }

    /// <summary>Lo deja emitido. Lo llama el motor dentro de la transacción de emisión, con todo ya calculado.</summary>
    internal void MarkIssued(AssignedNumber? number, DateOnly issuedOn, string status, Guid userId, DateTimeOffset now)
    {
        if (number is not null)
        {
            (SeriesId, NumberPrefix, Number, NumberText, NumberingRuleSetId) =
                (number.SeriesId, number.Prefix, number.Number, number.Text, number.NumberingRuleSetId);
        }

        DocumentDate ??= issuedOn;
        PostingDate ??= DocumentDate;
        (Status, IssuedAt, IssuedBy) = (status, now, userId);
    }

    /// <summary>Cambia de estado en una pista. La transición ya la validó el motor.</summary>
    internal void Move(DocumentTrack track, DocumentState to, string? reason, DateTimeOffset now)
    {
        if (track == DocumentTrack.Fiscal)
        {
            FiscalStatus = to.Code;
        }
        else
        {
            Status = to.Code;
            if (to.IsVoided)
            {
                VoidedAt = now;
            }
        }

        if (reason is not null)
        {
            StatusReason = reason;
        }
    }

    internal void AttachPdf(string objectKey, DateTimeOffset now) => (PdfObjectKey, PdfGeneratedAt) = (objectKey, now);

    public string StatusOf(DocumentTrack track) => track == DocumentTrack.Fiscal ? FiscalStatus : Status;

    private Result SetHeader(DocumentHeader header)
    {
        ArgumentNullException.ThrowIfNull(header);
        if (!IsCurrency(header.CurrencyCode) || !IsCurrency(header.BaseCurrencyCode) ||
            (header.ReferenceCurrencyCode is { } reference && !IsCurrency(reference)))
        {
            return Result.Failure(DocumentErrors.CurrencyInvalid);
        }

        if (header.DocumentDate is { } date && header.PostingDate < date)
        {
            return Result.Failure(DocumentErrors.PostingBeforeDocumentDate);
        }

        if (header.Notes is { Length: > NotesMaxLength } || header.PointOfSale is { Length: > PointOfSaleMaxLength })
        {
            return Result.Failure(DocumentErrors.FieldTooLong);
        }

        if (!Json.IsObject(header.Ext))
        {
            return Result.Failure(DocumentErrors.ExtInvalid);
        }

        // Cambiar de moneda en el borrador suelta las tasas que se hubieran fijado: ya no corresponden.
        if (CurrencyCode != header.CurrencyCode || BaseCurrencyCode != header.BaseCurrencyCode)
        {
            (ExchangeRate, ExchangeRateId, ExchangeRateSource, ExchangeRateDate) = (1m, null, null, null);
        }

        if (ReferenceCurrencyCode != header.ReferenceCurrencyCode)
        {
            (ReferenceRate, ReferenceRateId) = (null, null);
        }

        (CompanyId, BranchId, PartyId, CurrencyCode, BaseCurrencyCode, ReferenceCurrencyCode) = (
            header.CompanyId, header.BranchId, header.PartyId, header.CurrencyCode, header.BaseCurrencyCode, header.ReferenceCurrencyCode);
        (DocumentDate, PostingDate, PointOfSale, Notes, Ext) =
            (header.DocumentDate, header.PostingDate, header.PointOfSale, header.Notes, header.Ext);
        return Result.Success();
    }

    private Error? Editable() => IsEditable ? null : DocumentErrors.NotEditable.With("status", Status);

    private void RenumberLines()
    {
        var number = 1;
        foreach (var line in _lines.Where(l => l.Kind == DocumentLineKind.Item))
        {
            line.Renumber(number++);
        }

        foreach (var line in _lines.Where(l => l.Kind != DocumentLineKind.Item))
        {
            line.Renumber(number++);
        }
    }

    private static bool IsCurrency(string? code) => code is { Length: 3 } && code.All(char.IsAsciiLetterUpper);
}
