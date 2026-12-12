using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.BuildingBlocks.Pagination;

/// <summary>Parámetros de una lista (<c>?cursor=...&amp;limit=...</c>); úselo con <c>[AsParameters]</c>.</summary>
public sealed record PageRequest(string? Cursor = null, int? Limit = null)
{
    public const int DefaultLimit = 50;
    public const int MaxLimit = 200;

    /// <summary>Límite efectivo; fuera de rango es un error del cliente, no se recorta en silencio.</summary>
    internal int EffectiveLimit => Limit switch
    {
        null => DefaultLimit,
        >= 1 and <= MaxLimit => Limit.Value,
        _ => throw new DomainException(PaginationErrors.LimitInvalid.With("max", MaxLimit)),
    };
}

/// <summary>Página de resultados. <see cref="NextCursor"/> es opaco: se devuelve tal cual para pedir la siguiente.</summary>
public sealed record CursorPage<T>(IReadOnlyList<T> Items, string? NextCursor)
{
    public bool HasMore => NextCursor is not null;

    public CursorPage<TResult> Map<TResult>(Func<T, TResult> map) => new([.. Items.Select(map)], NextCursor);
}

public static class PaginationErrors
{
    public static readonly Error CursorInvalid = Error.Validation(
        "pagination.cursor_invalid", "El cursor no es válido para esta lista. Vuelva a la primera página.");

    public static readonly Error LimitInvalid = Error.Validation(
        "pagination.limit_invalid", $"El tamaño de página debe estar entre 1 y {PageRequest.MaxLimit}.");
}
