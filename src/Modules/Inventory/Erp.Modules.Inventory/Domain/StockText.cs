namespace Erp.Modules.Inventory.Domain;

/// <summary>Números de lote y de serie: sin espacios alrededor y en mayúsculas, para que se encuentren como sea que se escriban.</summary>
internal static class StockText
{
    public const int NumberMaxLength = 60;

    /// <summary><c>null</c> si está vacío, es muy largo o tiene caracteres de control.</summary>
    public static string? NormalizeNumber(string? number) =>
        number?.Trim().ToUpperInvariant() is { Length: > 0 and <= NumberMaxLength } value && !value.Any(char.IsControl) ? value : null;
}
