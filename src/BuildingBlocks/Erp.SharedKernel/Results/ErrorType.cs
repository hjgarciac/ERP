namespace Erp.SharedKernel.Results;

/// <summary>Categoría de un error; la API la traduce a un código HTTP (ProblemDetails).</summary>
public enum ErrorType
{
    /// <summary>Regla de negocio incumplida (422).</summary>
    Failure = 0,
    Validation = 1,
    NotFound = 2,
    Conflict = 3,
    Forbidden = 4,

    /// <summary>Falló un sistema externo del que depende la operación (502).</summary>
    ExternalFailure = 5,
}
