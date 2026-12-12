namespace Erp.SharedKernel.Results;

/// <summary>
/// Error de dominio con código estable (p. ej. <c>catalog.product.sku_required</c>).
/// El código es contrato público: no se cambia una vez publicado. La UI traduce <see cref="MessageKey"/> con
/// <see cref="Args"/>; <see cref="Message"/> es solo una ayuda para logs y para quien lee el JSON.
/// </summary>
public sealed record Error(string Code, string Message, ErrorType Type = ErrorType.Failure)
{
    /// <summary>Prefijo de las claves de traducción de errores: <c>errors.&lt;código&gt;</c>.</summary>
    public const string MessageKeyPrefix = "errors.";

    public static readonly Error None = new(string.Empty, string.Empty);

    /// <summary>Clave de traducción del mensaje.</summary>
    public string MessageKey => MessageKeyPrefix + Code;

    /// <summary>Valores para interpolar en el mensaje traducido (p. ej. <c>available</c>, <c>requested</c>).</summary>
    public IReadOnlyDictionary<string, object?>? Args { get; init; }

    public static Error Validation(string code, string message) => new(code, message, ErrorType.Validation);

    public static Error NotFound(string code, string message) => new(code, message, ErrorType.NotFound);

    public static Error Conflict(string code, string message) => new(code, message, ErrorType.Conflict);

    /// <summary>Copia con un argumento más para el mensaje traducido.</summary>
    public Error With(string name, object? value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var args = Args is null ? new Dictionary<string, object?>(StringComparer.Ordinal) : new(Args, StringComparer.Ordinal);
        args[name] = value;
        return this with { Args = args };
    }
}
