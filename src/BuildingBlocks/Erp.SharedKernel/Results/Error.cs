namespace Erp.SharedKernel.Results;

/// <summary>
/// Error de dominio con código estable (p. ej. <c>catalog.product.sku_required</c>).
/// El código es contrato público: no se cambia una vez publicado.
/// </summary>
public sealed record Error(string Code, string Message, ErrorType Type = ErrorType.Failure)
{
    public static readonly Error None = new(string.Empty, string.Empty);

    public static Error Validation(string code, string message) => new(code, message, ErrorType.Validation);

    public static Error NotFound(string code, string message) => new(code, message, ErrorType.NotFound);

    public static Error Conflict(string code, string message) => new(code, message, ErrorType.Conflict);
}
