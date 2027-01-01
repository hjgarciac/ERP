using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Erp.Rules;

namespace Erp.Localization.Abstractions.Packages;

/// <summary>Lo que una versión del paquete agrega, cambia o quita respecto de la anterior.</summary>
/// <param name="Version">Versión del paquete que trajo estos datos.</param>
/// <param name="Changes">Datos nuevos o que reemplazan a otros con la misma clave.</param>
/// <param name="Removed">Claves que dejan de existir, por archivo (<c>rules</c>, <c>taxes</c>...).</param>
/// <param name="Checksum">Huella del contenido: una versión publicada no se edita, se agrega otra.</param>
public sealed record PackageSeedVersion(
    SemanticVersion Version, PackageData Changes, IReadOnlyDictionary<string, IReadOnlyList<string>> Removed, string Checksum);

/// <summary>
/// Paquete de país instalado: su manifiesto y sus datos, leídos de los recursos incrustados <c>manifest.json</c> y
/// <c>Seeds/{versión}/*.json</c> (más <c>templates/{tipo}.liquid</c>). Los archivos admiten comentarios.
/// </summary>
public sealed partial class LocalizationPackage
{
    private const string ManifestName = "manifest.json";
    private const string SeedsFolder = "Seeds/";
    private const string TemplatesFolder = "templates/";
    private const string TemplateExtension = ".liquid";
    private const string RemovedFile = "removed.json";

    private readonly Dictionary<SemanticVersion, PackageData> _byVersion = [];

    private LocalizationPackage(PackageManifest manifest, IReadOnlyList<PackageSeedVersion> seeds)
    {
        Manifest = manifest;
        Seeds = seeds;
        var data = PackageData.Empty;
        foreach (var seed in seeds)
        {
            data = Merge(data, seed);
            Validate(manifest, seed.Version, data);
            _byVersion[seed.Version] = data;
        }
    }

    public PackageManifest Manifest { get; }

    /// <summary>De la más antigua a la más nueva.</summary>
    public IReadOnlyList<PackageSeedVersion> Seeds { get; }

    /// <summary>Datos de la versión instalada.</summary>
    public PackageData Data => DataAt(Manifest.Version);

    /// <summary>Datos que ve una empresa con esa versión activa: los de todas las semillas hasta ella.</summary>
    public PackageData DataAt(SemanticVersion version) =>
        Seeds.LastOrDefault(s => s.Version <= version) is { } seed ? _byVersion[seed.Version] : PackageData.Empty;

    /// <summary>Lee el paquete incrustado en un ensamblado.</summary>
    /// <exception cref="PackageException">Falta el manifiesto o algún dato no es válido.</exception>
    public static LocalizationPackage Load(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var name in assembly.GetManifestResourceNames())
        {
            if (name == ManifestName || name.StartsWith(SeedsFolder, StringComparison.Ordinal))
            {
                using var reader = new StreamReader(assembly.GetManifestResourceStream(name)!);
                files[name] = reader.ReadToEnd();
            }
        }

        return Parse(assembly.GetName().Name!, files);
    }

    /// <summary>Arma el paquete a partir del contenido de sus archivos, por ruta con «/».</summary>
    public static LocalizationPackage Parse(string source, IReadOnlyDictionary<string, string> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        if (!files.TryGetValue(ManifestName, out var text))
        {
            throw new PackageException($"{source}: falta {ManifestName}.");
        }

        var manifest = Read<PackageManifest>(source, ManifestName, text);
        manifest.EnsureValid();
        var seeds = files.Where(f => f.Key.StartsWith(SeedsFolder, StringComparison.Ordinal))
            .Select(f => (Parts: f.Key[SeedsFolder.Length..].Split('/', 2), Text: f.Value))
            .GroupBy(f => f.Parts[0], StringComparer.Ordinal)
            .Select(g => ReadSeed(
                manifest, g.Key, g.ToDictionary(f => f.Parts.Length > 1 ? f.Parts[1] : string.Empty, f => f.Text, StringComparer.Ordinal), files))
            .OrderBy(s => s.Version)
            .ToList();
        return new LocalizationPackage(manifest, seeds);
    }

    private static PackageSeedVersion ReadSeed(
        PackageManifest manifest, string folder, Dictionary<string, string> files, IReadOnlyDictionary<string, string> all)
    {
        if (!SemanticVersion.TryParse(folder, out var version))
        {
            throw new PackageException($"{manifest.Code}: la carpeta Seeds/{folder} debe llamarse como la versión que trajo los datos.");
        }

        if (version > manifest.Version)
        {
            throw new PackageException($"{manifest.Code}: Seeds/{folder} es posterior a la versión {manifest.Version} del manifiesto.");
        }

        var source = $"{manifest.Code} Seeds/{folder}";
        var pending = new Dictionary<string, string>(files, StringComparer.Ordinal);
        IReadOnlyList<T> List<T>(string name)
            where T : class, IPackageSeed
        {
            if (!pending.Remove(name + ".json", out var content))
            {
                return [];
            }

            var items = Read<List<T>>(source, name + ".json", content);
            var repeated = items.GroupBy(i => i.Key, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1);
            return repeated is null ? items : throw new PackageException($"{source}/{name}.json: '{repeated.Key}' está repetido.");
        }

        var templates = pending.Keys.Where(IsTemplate).Order(StringComparer.Ordinal).ToList();
        var changes = new PackageData
        {
            Taxes = List<TaxSeed>("taxes"),
            Rules = List<RuleSeed>("rules"),
            ValueUnits = List<ValueUnitSeed>("value-units"),
            DocumentTypes = List<DocumentTypeSeed>("document-types"),
            IdTypes = List<IdTypeSeed>("id-types"),
            FiscalAttributes = List<FiscalAttributeSeed>("fiscal-attributes"),
            ProductTaxCategories = List<ProductTaxCategorySeed>("product-tax-categories"),
            ProductWithholdingCategories = List<ProductWithholdingCategorySeed>("product-withholding-categories"),
            Templates =
            [
                .. templates.Where(t => !IsFragment(t))
                    .Select(t => new TemplateSeed(t[TemplatesFolder.Length..^TemplateExtension.Length], Expand(source, t, pending, EarlierFragments(all, version)))),
            ],
            FiscalDeadlines = List<FiscalDeadlineSeed>("fiscal-calendar"),
            ReportFormats = List<ReportFormatSeed>("report-formats"),
            PrintFields = List<PrintFieldSeed>("print-fields"),
            DocumentRetentions = List<DocumentRetentionSeed>("retention"),
        };
        templates.ForEach(t => pending.Remove(t));
        var removed = pending.Remove(RemovedFile, out var removals)
            ? Read<Dictionary<string, IReadOnlyList<string>>>(source, RemovedFile, removals)
            : [];
        if (pending.Count > 0)
        {
            throw new PackageException($"{source}: archivo desconocido '{pending.Keys.First()}'.");
        }

        return new PackageSeedVersion(version, changes, removed, Checksum(files));
    }

    private static bool IsTemplate(string path) =>
        path.StartsWith(TemplatesFolder, StringComparison.Ordinal) && path.EndsWith(TemplateExtension, StringComparison.Ordinal);

    /// <summary>Trozo que comparten varias plantillas, también de versiones posteriores: <c>templates/_nombre.liquid</c>.</summary>
    private static bool IsFragment(string path) => path[TemplatesFolder.Length] == '_';

    /// <summary>Los trozos de las versiones anteriores; de cada uno, el más nuevo.</summary>
    private static Dictionary<string, string> EarlierFragments(IReadOnlyDictionary<string, string> all, SemanticVersion version)
    {
        var fragments = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (seed, path, text) in all.Where(f => f.Key.StartsWith(SeedsFolder, StringComparison.Ordinal))
            .Select(f => (Parts: f.Key[SeedsFolder.Length..].Split('/', 2), f.Value))
            .Where(f => f.Parts.Length > 1 && IsTemplate(f.Parts[1]) && IsFragment(f.Parts[1]))
            .Select(f => (Seed: SemanticVersion.TryParse(f.Parts[0], out var v) ? v : null, Path: f.Parts[1], Text: f.Value))
            .Where(f => f.Seed is not null && f.Seed < version)
            .OrderBy(f => f.Seed))
        {
            fragments[path] = text;
        }

        return fragments;
    }

    /// <summary>
    /// Copia cada <c>{% include "_nombre" %}</c> dentro de la plantilla: la que guarda una empresa queda completa y se puede cambiar
    /// sola. Un trozo no incluye otros.
    /// </summary>
    private static string Expand(
        string source, string path, Dictionary<string, string> files, Dictionary<string, string> earlier) => IncludePattern().Replace(
        files[path],
        match =>
        {
            var name = $"{TemplatesFolder}{match.Groups["name"].Value}{TemplateExtension}";
            return files.TryGetValue(name, out var fragment) || earlier.TryGetValue(name, out fragment)
                ? fragment.TrimEnd()
                : throw new PackageException($"{source}/{path}: no existe el trozo '{match.Groups["name"].Value}'.");
        });

    [GeneratedRegex("\\{%\\s*include\\s+\"(?<name>_[a-z_]+)\"\\s*%\\}", RegexOptions.CultureInvariant)]
    private static partial Regex IncludePattern();

    private static T Read<T>(string source, string name, string text)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(text, PackageData.Json.Options) ?? throw new PackageException($"{source}/{name} está vacío.");
        }
        catch (JsonException ex)
        {
            throw new PackageException($"{source}/{name}: {ex.Message}", ex);
        }
    }

    /// <summary>No depende de los finales de línea con que se haya descargado el repositorio.</summary>
    private static string Checksum(Dictionary<string, string> files)
    {
        var all = string.Join('\0', files.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => f.Key + "\0" + f.Value.ReplaceLineEndings("\n")));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(all)));
    }

    private static PackageData Merge(PackageData previous, PackageSeedVersion seed)
    {
        var removed = new Dictionary<string, IReadOnlyList<string>>(seed.Removed, StringComparer.Ordinal);
        IReadOnlyList<T> Apply<T>(string name, IReadOnlyList<T> before, IReadOnlyList<T> changes)
            where T : IPackageSeed
        {
            var result = before.ToDictionary(i => i.Key, StringComparer.Ordinal);
            if (removed.Remove(name, out var keys) && keys.FirstOrDefault(k => !result.Remove(k)) is { } missing)
            {
                throw new PackageException($"Seeds/{seed.Version}/{RemovedFile}: no hay '{missing}' en {name}.");
            }

            foreach (var change in changes)
            {
                result[change.Key] = change;
            }

            return [.. result.Values.OrderBy(i => i.Key, StringComparer.Ordinal)];
        }

        var merged = new PackageData
        {
            Taxes = Apply("taxes", previous.Taxes, seed.Changes.Taxes),
            Rules = Apply("rules", previous.Rules, seed.Changes.Rules),
            ValueUnits = Apply("value-units", previous.ValueUnits, seed.Changes.ValueUnits),
            DocumentTypes = Apply("document-types", previous.DocumentTypes, seed.Changes.DocumentTypes),
            IdTypes = Apply("id-types", previous.IdTypes, seed.Changes.IdTypes),
            FiscalAttributes = Apply("fiscal-attributes", previous.FiscalAttributes, seed.Changes.FiscalAttributes),
            ProductTaxCategories = Apply("product-tax-categories", previous.ProductTaxCategories, seed.Changes.ProductTaxCategories),
            ProductWithholdingCategories = Apply(
                "product-withholding-categories", previous.ProductWithholdingCategories, seed.Changes.ProductWithholdingCategories),
            Templates = Apply("templates", previous.Templates, seed.Changes.Templates),
            FiscalDeadlines = Apply("fiscal-calendar", previous.FiscalDeadlines, seed.Changes.FiscalDeadlines),
            ReportFormats = Apply("report-formats", previous.ReportFormats, seed.Changes.ReportFormats),
            PrintFields = Apply("print-fields", previous.PrintFields, seed.Changes.PrintFields),
            DocumentRetentions = Apply("retention", previous.DocumentRetentions, seed.Changes.DocumentRetentions),
        };
        return removed.Count == 0
            ? merged
            : throw new PackageException($"Seeds/{seed.Version}/{RemovedFile}: '{removed.Keys.First()}' no es una clase de datos.");
    }

    private static void Validate(PackageManifest manifest, SemanticVersion version, PackageData data)
    {
        var source = $"{manifest.Code} {version}";
        var prefix = manifest.Code + "_";
        foreach (var code in data.ValueUnits.Select(u => u.Code).Concat(data.IdTypes.Select(i => i.Code)))
        {
            // Son comunes a toda la instalación o a todo el tenant: sin prefijo, dos países chocarían.
            Ensure(code.StartsWith(prefix, StringComparison.Ordinal), $"'{code}' debe empezar por '{prefix}'.");
        }

        foreach (var tax in data.Taxes.Where(t => t.Certificate))
        {
            Ensure(tax.Withholding, $"'{tax.Code}' pide comprobante y no es una retención.");
        }

        foreach (var unit in data.ValueUnits.Where(u => u.Rate is not null))
        {
            Ensure(
                ValueUnitTable.Create([new ValueUnit(unit.Code, unit.ValidFrom, null, unit.Value, unit.Rate)]).IsSuccess,
                $"la tasa de '{unit.Key}' no es válida.");
        }

        foreach (var (key, from, to) in data.Taxes.SelectMany(t => t.Rates.Select(r => ($"{t.Code}.{r.Code}", (DateOnly?)r.ValidFrom, r.ValidTo)))
                     .Concat(data.Rules.Select(r => (r.Key, (DateOnly?)r.ValidFrom, r.ValidTo)))
                     .Concat(data.ValueUnits.Select(u => (u.Key, (DateOnly?)u.ValidFrom, u.ValidTo)))
                     .Concat(data.DocumentTypes.Select(d => (d.Key, (DateOnly?)d.ValidFrom, d.ValidTo))))
        {
            Ensure(to is null || to >= from, $"la vigencia de '{key}' termina antes de empezar.");
        }

        foreach (var (key, periods) in data.Taxes.SelectMany(t => t.Rates.GroupBy(r => r.Code, StringComparer.Ordinal)
                     .Select(g => ($"{t.Code}.{g.Key}", g.OrderBy(r => r.ValidFrom).ToList()))))
        {
            Ensure(
                !periods.Zip(periods.Skip(1)).Any(p => p.First.ValidTo is not { } end || end >= p.Second.ValidFrom),
                $"los periodos de la tarifa '{key}' se solapan.");
        }

        foreach (var rule in data.Rules)
        {
            Ensure(Taxes.TaxRuleBaseSets.All.Contains(rule.Set, StringComparer.Ordinal), $"conjunto de reglas '{rule.Set}' desconocido.");
        }

        foreach (var attribute in data.FiscalAttributes)
        {
            var allowed = attribute.TaxInput is null || Taxes.TaxRuleInputs.For(attribute.Scope).Contains(attribute.TaxInput, StringComparer.Ordinal);
            Ensure(allowed, $"'{attribute.Code}' no puede alimentar '{attribute.TaxInput}'.");
            Ensure(!attribute.Multiple || attribute.TaxInput is null, $"'{attribute.Code}' admite varios valores: no puede alimentar una regla.");
        }

        foreach (var input in data.FiscalAttributes.Where(a => a.TaxInput is not null).GroupBy(a => a.TaxInput, StringComparer.Ordinal))
        {
            Ensure(input.Count() == 1, $"dos atributos alimentan '{input.Key}'.");
        }

        foreach (var problem in FiscalSeedRules.Problems(data))
        {
            Ensure(false, problem + ".");
        }

        void Ensure(bool condition, string message)
        {
            if (!condition)
            {
                throw new PackageException($"{source}: {message}");
            }
        }
    }
}
