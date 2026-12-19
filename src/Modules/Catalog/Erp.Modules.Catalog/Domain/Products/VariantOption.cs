using Erp.SharedKernel.Results;

namespace Erp.Modules.Catalog.Domain.Products;

/// <summary>Lo que distingue a una variante: «Talla» = «M».</summary>
public sealed record VariantOption(string Name, string Value);

internal static class VariantOptions
{
    public const int MaxCount = 5;
    public const int MaxLength = 40;

    /// <summary>Cabe cualquier combinación con sus separadores.</summary>
    public const int KeyMaxLength = MaxCount * (MaxLength + 1);

    /// <summary>Los atributos sin espacios en los extremos y en el orden y con los nombres de las demás variantes.</summary>
    /// <param name="attributes">Los que escribió el usuario.</param>
    /// <param name="model">Los de otra variante del mismo producto; <c>null</c> si es la primera.</param>
    public static Result<IReadOnlyList<VariantOption>> Validate(
        IReadOnlyList<VariantOption> attributes, IReadOnlyList<VariantOption>? model)
    {
        List<VariantOption> clean =
            [.. attributes.Select(a => new VariantOption(a.Name?.Trim() ?? string.Empty, a.Value?.Trim() ?? string.Empty))];
        if (clean.Count is 0 or > MaxCount || !clean.TrueForAll(a => IsText(a.Name) && IsText(a.Value)) ||
            clean.DistinctBy(a => a.Name, StringComparer.OrdinalIgnoreCase).Count() != clean.Count)
        {
            return Result.Failure<IReadOnlyList<VariantOption>>(ProductPartErrors.AttributesInvalid);
        }

        if (model is null)
        {
            return Result.Success<IReadOnlyList<VariantOption>>(clean);
        }

        var ordered = new List<VariantOption>();
        foreach (var expected in model)
        {
            if (clean.Find(a => string.Equals(a.Name, expected.Name, StringComparison.OrdinalIgnoreCase)) is { } match)
            {
                ordered.Add(match with { Name = expected.Name });
            }
        }

        return ordered.Count == model.Count && clean.Count == model.Count
            ? Result.Success<IReadOnlyList<VariantOption>>(ordered)
            : Result.Failure<IReadOnlyList<VariantOption>>(ProductPartErrors.AttributesDiffer);
    }

    /// <summary>«M» y «m» son la misma talla. El separador es un carácter de control, que un valor no puede llevar.</summary>
    public static string KeyOf(IEnumerable<VariantOption> attributes) =>
        string.Join('\u001f', attributes.Select(a => a.Value.ToLowerInvariant()));

    private static bool IsText(string text) => text.Length is > 0 and <= MaxLength && !text.Any(char.IsControl);
}
