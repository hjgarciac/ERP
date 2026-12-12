using Erp.SharedKernel.Results;

namespace Erp.BuildingBlocks.Errors;

/// <summary>Errores que no son de ningún módulo. Sus códigos son contrato público.</summary>
public static class CommonErrors
{
    public static readonly Error ConcurrencyConflict = Error.Conflict(
        "concurrency.conflict", "Otro usuario modificó o eliminó este registro. Vuelva a cargarlo y repita el cambio.");

    public static readonly Error ValidationFailed = Error.Validation("validation.failed", "Hay datos inválidos en la petición.");

    public static readonly Error InvalidRequest = Error.Validation("request.invalid", "La petición no tiene el formato esperado.");

    public static readonly Error Unexpected = new("internal.unexpected", "Ocurrió un error inesperado.");
}
