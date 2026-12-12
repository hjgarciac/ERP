namespace Erp.SharedKernel.Results;

/// <summary>Categoría de un error; el host la traduce a un código HTTP (ProblemDetails).</summary>
public enum ErrorType
{
    Failure = 0,
    Validation = 1,
    NotFound = 2,
    Conflict = 3,
    Forbidden = 4,
}
