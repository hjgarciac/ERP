using System.Text;
using System.Text.Json;
using Erp.BuildingBlocks.Errors;
using Erp.BuildingBlocks.Persistence;
using Erp.SharedKernel.Results;
using FluentValidation.Results;

namespace Erp.BuildingBlocks.Validation;

/// <summary>Error de un campo: código estable, clave de traducción y valores del mensaje (p. ej. <c>MaxLength</c>).</summary>
public sealed record FieldError(string Code, string MessageKey, IReadOnlyDictionary<string, object?>? Args);

/// <summary>Traduce los fallos de FluentValidation a la extensión <c>errors</c> de ProblemDetails.</summary>
public static class ValidationProblem
{
    private const string DefaultCodePrefix = "validation.";
    private const string ValidatorSuffix = "Validator";

    // Datos del propio FluentValidation que no sirven para traducir; el valor rechazado puede ser sensible.
    private static readonly HashSet<string> HiddenPlaceholders = new(StringComparer.Ordinal)
    {
        "PropertyName", "PropertyValue", "PropertyPath", "CollectionIndex",
    };

    /// <summary>Extensiones del ProblemDetails 400 <c>validation.failed</c>, con los errores por campo en camelCase.</summary>
    public static Dictionary<string, object?> Extensions(IEnumerable<ValidationFailure> failures)
    {
        var extensions = ErrorResults.Extensions(CommonErrors.ValidationFailed);
        extensions[ErrorResults.ErrorsExtension] = failures
            .GroupBy(f => FieldPath(f.PropertyName), StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(ToFieldError).ToArray(), StringComparer.Ordinal);
        return extensions;
    }

    /// <summary>
    /// Los códigos propios (<c>WithErrorCode("catalog.product.sku_required")</c>) se conservan; los predeterminados
    /// (<c>NotEmptyValidator</c>) pasan a <c>validation.not_empty</c>.
    /// </summary>
    internal static string CodeOf(string? errorCode)
    {
        if (string.IsNullOrEmpty(errorCode))
        {
            return DefaultCodePrefix + "invalid";
        }

        if (errorCode.Contains('.', StringComparison.Ordinal))
        {
            return errorCode;
        }

        var name = errorCode.EndsWith(ValidatorSuffix, StringComparison.Ordinal) ? errorCode[..^ValidatorSuffix.Length] : errorCode;
        return DefaultCodePrefix + SnakeCase.Convert(name);
    }

    /// <summary><c>Lines[0].UnitPrice</c> → <c>lines[0].unitPrice</c>, como en el JSON de la petición.</summary>
    internal static string FieldPath(string? propertyName)
    {
        var path = new StringBuilder();
        foreach (var segment in (propertyName ?? string.Empty).Split('.'))
        {
            path.Append(path.Length > 0 ? "." : string.Empty).Append(JsonNamingPolicy.CamelCase.ConvertName(segment));
        }

        return path.ToString();
    }

    private static FieldError ToFieldError(ValidationFailure failure)
    {
        var code = CodeOf(failure.ErrorCode);
        var args = failure.FormattedMessagePlaceholderValues?
            .Where(p => !HiddenPlaceholders.Contains(p.Key))
            .ToDictionary(p => JsonNamingPolicy.CamelCase.ConvertName(p.Key), p => ToJsonValue(p.Value), StringComparer.Ordinal);
        return new FieldError(code, Error.MessageKeyPrefix + code, args is { Count: > 0 } ? args : null);
    }

    private static object? ToJsonValue(object? value) =>
        value is null or string or bool or int or long or decimal or DateOnly or DateTimeOffset ? value : value.ToString();
}
