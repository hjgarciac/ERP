using Erp.SharedKernel.Results;

namespace Erp.Modules.Localization.Domain;

/// <summary>Códigos estables de la conexión y la transmisión fiscal.</summary>
public static class FiscalErrors
{
    public static readonly Error ConnectionNotFound =
        Error.NotFound("localization.fiscal.connection_not_found", "La conexión fiscal no existe.");

    public static readonly Error CompanyNotFound =
        Error.NotFound("localization.fiscal.company_not_found", "La empresa no existe.");

    public static readonly Error ProviderUnknown = Error.Validation(
        "localization.fiscal.provider_unknown", "El paquete de país de la empresa no tiene ese proveedor en ese ambiente.");

    public static readonly Error ContractUnknown =
        Error.Validation("localization.fiscal.contract_unknown", "El contrato debe ser el predeterminado o el propio.");

    public static readonly Error FieldInvalid =
        Error.Validation("localization.fiscal.field_invalid", "Un dato de la conexión falta, sobra o no es válido.");

    public static readonly Error SecretsNotAllowed = Error.Validation(
        "localization.fiscal.secrets_not_allowed", "Con el contrato predeterminado, las credenciales no las pone la empresa.");

    public static readonly Error ConnectionClosed =
        Error.Conflict("localization.fiscal.connection_closed", "La conexión está cerrada: cree otra.");

    public static readonly Error ConnectionNotTested = Error.Conflict(
        "localization.fiscal.connection_not_tested", "La conexión necesita una prueba correcta con sus datos actuales antes de activarse.");

    public static readonly Error SimulatorNotAllowed = Error.Conflict(
        "localization.fiscal.simulator_not_allowed", "El proveedor simulado solo se puede usar en tenants de prueba o de demostración.");

    /// <summary>El documento queda emitido, sin validar.</summary>
    public static readonly Error ConnectionRequired =
        Error.Conflict("localization.fiscal.connection_required", "La empresa no tiene una conexión fiscal activa.");

    /// <summary>Se resuelve sola cuando el documento corregido quede aceptado.</summary>
    public static readonly Error ReferencePending = Error.Conflict(
        "localization.fiscal.reference_pending", "El documento que corrige todavía no ha sido aceptado por el organismo fiscal.");

    /// <summary>Lo aceptado por un simulador o en pruebas no existe en producción, ni al revés: esperar no lo arregla.</summary>
    public static readonly Error ReferenceOtherEnvironment = Error.Conflict(
        "localization.fiscal.reference_other_environment", "El documento que corrige se aceptó en otro ambiente: esta nota no se puede transmitir.");

    public static readonly Error SecretsUnavailable = Error.Conflict(
        "localization.fiscal.secrets_unavailable", "Las credenciales de la conexión no están o no se pueden leer: cárguelas de nuevo.");

    public static readonly Error DocumentNotFound =
        Error.NotFound("localization.fiscal.document_not_found", "El documento no tiene transmisiones o ya no existe.");

    public static readonly Error NotResendable =
        Error.Conflict("localization.fiscal.not_resendable", "El documento ya fue aceptado o se anuló: no se puede volver a enviar.");

    public static readonly Error PdfNotReady =
        Error.NotFound("localization.fiscal.pdf_not_ready", "El PDF del documento todavía no está listo.");

    public static readonly Error RecipientMissing = Error.Conflict(
        "localization.fiscal.recipient_missing", "El tercero no tiene un contacto activo con correo.");

    /// <summary>Fuera de producción nada se le envía al tercero de verdad.</summary>
    public static readonly Error TestMailboxMissing = Error.Conflict(
        "localization.fiscal.test_mailbox_missing", "Falta configurar el buzón de prueba que recibe los correos que no son de producción.");

    public static readonly Error NotDeliverable = Error.Conflict(
        "localization.fiscal.not_deliverable", "Solo se envían los documentos aceptados que el país pide entregar.");

    public static readonly Error DeliveryInProgress =
        Error.Conflict("localization.fiscal.delivery_in_progress", "El documento ya se está enviando.");

    public static readonly Error TransmissionInProgress = Error.Conflict(
        "localization.fiscal.transmission_in_progress",
        "El documento se envió y aún no hay respuesta del organismo fiscal: espere el resultado antes de anularlo.");
}
