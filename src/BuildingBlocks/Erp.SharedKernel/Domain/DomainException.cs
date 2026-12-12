using Erp.SharedKernel.Results;

namespace Erp.SharedKernel.Domain;

/// <summary>
/// Violación de un invariante de dominio que no se puede expresar como <see cref="Result"/>
/// (p. ej. operadores aritméticos). Lleva un <see cref="Results.Error"/> con código estable.
/// </summary>
public class DomainException : Exception
{
    public DomainException()
        : this(new Error("domain.error", "Error de dominio."))
    {
    }

    public DomainException(string message)
        : this(new Error("domain.error", message))
    {
    }

    public DomainException(string message, Exception innerException)
        : base(message, innerException)
    {
        Error = new Error("domain.error", message);
    }

    public DomainException(Error error)
        : base(error?.Message)
    {
        ArgumentNullException.ThrowIfNull(error);
        Error = error;
    }

    public Error Error { get; }
}
