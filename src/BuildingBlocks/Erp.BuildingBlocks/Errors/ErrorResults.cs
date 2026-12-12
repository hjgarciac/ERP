using Erp.SharedKernel.Results;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;

namespace Erp.BuildingBlocks.Errors;

/// <summary>
/// Errores de la API como ProblemDetails (RFC 9457). Extensiones: <c>code</c> (contrato estable), <c>messageKey</c>
/// (clave de traducción) y <c>args</c> (valores del mensaje). <c>title</c> es solo una ayuda para quien lee el JSON.
/// </summary>
public static class ErrorResults
{
    public const string CodeExtension = "code";
    public const string MessageKeyExtension = "messageKey";
    public const string ArgsExtension = "args";
    public const string ErrorsExtension = "errors";
    public const string CorrelationIdExtension = "correlationId";

    /// <summary>Respuesta HTTP de un error de dominio (p. ej. el de un <see cref="Result"/> fallido).</summary>
    public static IResult ToProblem(this Error error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return Problem(StatusCodeOf(error.Type), error);
    }

    /// <summary>Igual que <see cref="ToProblem(Error)"/>, para endpoints que declaran su tipo de respuesta (OpenAPI).</summary>
    public static ProblemHttpResult ToTypedProblem(this Error error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return TypedResults.Problem(statusCode: StatusCodeOf(error.Type), title: error.Message, extensions: Extensions(error));
    }

    /// <summary>Igual que <see cref="ToProblem(Error)"/> con un código HTTP distinto del de su categoría.</summary>
    public static IResult Problem(int statusCode, Error error) =>
        Results.Problem(statusCode: statusCode, title: error?.Message, extensions: Extensions(error!));

    public static int StatusCodeOf(ErrorType type) => type switch
    {
        ErrorType.Validation => StatusCodes.Status400BadRequest,
        ErrorType.Forbidden => StatusCodes.Status403Forbidden,
        ErrorType.NotFound => StatusCodes.Status404NotFound,
        ErrorType.Conflict => StatusCodes.Status409Conflict,
        ErrorType.ExternalFailure => StatusCodes.Status502BadGateway,
        _ => StatusCodes.Status422UnprocessableEntity,
    };

    public static Dictionary<string, object?> Extensions(Error error)
    {
        ArgumentNullException.ThrowIfNull(error);
        var extensions = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            [CodeExtension] = error.Code,
            [MessageKeyExtension] = error.MessageKey,
        };
        if (error.Args is { Count: > 0 } args)
        {
            extensions[ArgsExtension] = args;
        }

        return extensions;
    }
}
