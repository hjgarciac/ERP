using Erp.BuildingBlocks.Pagination;

namespace Erp.BuildingBlocks.DataTransfer;

/// <summary>Lectura de los filtros de una exportación (los mismos de la lista en la Api, como texto).</summary>
public static class ExportParameters
{
    /// <summary>Páginas que piden las fuentes: la más grande que admite una lista.</summary>
    public const int PageSize = PageRequest.MaxLimit;

    public static string? Text(IReadOnlyDictionary<string, string> parameters, string name)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        return parameters.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value) ? value.Trim() : null;
    }

    public static Guid? Id(IReadOnlyDictionary<string, string> parameters, string name) =>
        Text(parameters, name) is { } text && Guid.TryParse(text, out var id) ? id : null;

    public static bool? Boolean(IReadOnlyDictionary<string, string> parameters, string name) =>
        Text(parameters, name) is { } text && bool.TryParse(text, out var value) ? value : null;

    /// <summary>Recorre todas las páginas de una lista por cursor.</summary>
    public static async IAsyncEnumerable<T> AllPagesAsync<T>(
        Func<PageRequest, CancellationToken, Task<CursorPage<T>>> read,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(read);
        string? cursor = null;
        do
        {
            var page = await read(new PageRequest(cursor, PageSize), cancellationToken);
            foreach (var item in page.Items)
            {
                yield return item;
            }

            cursor = page.NextCursor;
        }
        while (cursor is not null);
    }
}
