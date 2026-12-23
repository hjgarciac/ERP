using Erp.SharedKernel.Results;

namespace Erp.Documents.Model;

/// <summary>Por qué no se pudo crear, calcular, emitir o cambiar un documento. Sus códigos son contrato público.</summary>
public static class DocumentErrors
{
    /// <summary>Ya se emitió: se corrige con otro documento (nota, anulación), nunca editándolo. Con <c>status</c>.</summary>
    public static readonly Error NotEditable = Error.Conflict(
        "documents.not_editable", "El documento ya se emitió y no se puede modificar; corríjalo con otro documento.");

    public static readonly Error NotFound = Error.NotFound("documents.not_found", "El documento no existe.");

    /// <summary>Con <c>type</c>.</summary>
    public static readonly Error TypeUnknown = Error.Validation("documents.type_unknown", "El tipo de documento no está registrado.");

    /// <summary>Con <c>transition</c> y <c>status</c>.</summary>
    public static readonly Error TransitionNotAllowed = Error.Conflict(
        "documents.transition_not_allowed", "El documento no admite esa acción en su estado actual.");

    public static readonly Error NoLines = Error.Validation("documents.no_lines", "El documento necesita al menos una línea.");

    public static readonly Error BranchNotFound = Error.NotFound("documents.branch_not_found", "La sucursal del documento no existe.");

    public static readonly Error PartyRequired = Error.Validation("documents.party_required", "Indique el tercero del documento.");

    /// <summary>Con <c>line</c> (desde 1).</summary>
    public static readonly Error QuantityInvalid = Error.Validation(
        "documents.line.quantity_invalid", "La cantidad debe ser mayor que cero y con máximo 6 decimales.");

    /// <summary>Con <c>line</c>.</summary>
    public static readonly Error PriceInvalid = Error.Validation(
        "documents.line.price_invalid", "El precio unitario no puede ser negativo y admite máximo 8 decimales.");

    /// <summary>Con <c>line</c>.</summary>
    public static readonly Error DiscountInvalid = Error.Validation(
        "documents.line.discount_invalid", "El descuento debe estar entre 0 % y 100 % y no superar el valor de la línea.");

    /// <summary>Con <c>line</c>.</summary>
    public static readonly Error UnitRequired = Error.Validation("documents.line.unit_required", "Indique la unidad de medida.");

    /// <summary>Con <c>line</c>.</summary>
    public static readonly Error DescriptionInvalid = Error.Validation(
        "documents.line.description_invalid", "La descripción es obligatoria y admite máximo 500 caracteres.");

    /// <summary>Notas, punto de venta, categoría fiscal o lote más largos de lo admitido.</summary>
    public static readonly Error FieldTooLong = Error.Validation("documents.field_too_long", "Un campo supera la longitud admitida.");

    public static readonly Error LineNotFound = Error.NotFound("documents.line.not_found", "La línea no existe en el documento.");

    /// <summary>La línea técnica de redondeo la crea y la quita el cálculo; nadie la edita.</summary>
    public static readonly Error TechnicalLine = Error.Conflict(
        "documents.line.technical", "La línea de ajuste por redondeo la calcula el sistema y no se edita.");

    public static readonly Error CurrencyInvalid = Error.Validation(
        "documents.currency_invalid", "La moneda debe ser un código ISO 4217 de tres letras.");

    /// <summary>Con <c>currency</c>.</summary>
    public static readonly Error CurrencyUnknown = Error.Validation("documents.currency_unknown", "La moneda no existe.");

    public static readonly Error PostingBeforeDocumentDate = Error.Validation(
        "documents.posting_before_document_date", "La fecha contable no puede ser anterior a la fecha del documento.");

    public static readonly Error ExtInvalid = Error.Validation("documents.ext_invalid", "Los campos adicionales deben ser un objeto JSON.");

    /// <summary>La tasa se fija una vez; después ya no cambia.</summary>
    public static readonly Error RateAlreadyFixed = Error.Conflict("documents.rate_already_fixed", "La tasa del documento ya está fijada.");

    public static readonly Error RateInvalid = Error.Validation("documents.rate_invalid", "La tasa de cambio debe ser mayor que cero.");

    /// <summary>Con <c>reason</c>: lo pide la transición.</summary>
    public static readonly Error ReasonRequired = Error.Validation(
        "documents.reason_required", "Indique el motivo (máximo 500 caracteres).");

    /// <summary>Vincular más de lo que queda pendiente en la línea de origen. Con <c>line</c>, <c>pending</c> y <c>requested</c>.</summary>
    public static readonly Error LinkExceedsPending = Error.Conflict(
        "documents.link.exceeds_pending", "La cantidad supera lo que queda pendiente en el documento de origen.");

    public static readonly Error LinkSourceInvalid = Error.Validation(
        "documents.link.source_invalid", "El documento de origen no existe, no está emitido o está anulado.");

    public static readonly Error LinkQuantityInvalid = Error.Validation(
        "documents.link.quantity_invalid", "La cantidad vinculada debe ser mayor que cero.");

    /// <summary>El tipo toma las reglas de impuestos de sus orígenes y estos se calcularon con versiones distintas.</summary>
    public static readonly Error TaxRulesMismatch = Error.Conflict(
        "documents.tax_rules_mismatch", "Los documentos de origen se calcularon con versiones distintas de las reglas de impuestos.");

    /// <summary>
    /// Una regla de impuestos pide algo que solo puede pedir una retención: depender de un importe o calcularse sobre otro impuesto.
    /// Con <c>rule</c>.
    /// </summary>
    public static readonly Error TaxRuleInvalid = Error.Conflict(
        "documents.tax_rule_invalid", "Una regla de impuestos depende de un importe o de otro impuesto y no es una retención.");

    /// <summary>El cálculo dio un importe fuera de los límites de almacenamiento.</summary>
    public static readonly Error AmountOutOfRange = Error.Validation(
        "documents.amount_out_of_range", "Un importe del documento es demasiado grande.");

    /// <summary>Un paso del cálculo o la calculadora de impuestos dio un resultado incoherente con las líneas.</summary>
    public static readonly Error CalculationInconsistent = new(
        "documents.calculation_inconsistent", "El cálculo del documento no es coherente; revise la configuración de impuestos.");
}
