using System.Text.Json.Nodes;
using Erp.Localization.Abstractions.Packages;
using Erp.SharedKernel.Domain;

namespace Erp.Modules.Localization.Domain;

/// <summary>Un dato del paquete (tarifa, plantilla, código legal...) tal como lo tiene una empresa.</summary>
public sealed class CompanyPackageItem : Entity<Guid>, ITenantOwned
{
    private CompanyPackageItem(Guid id)
        : base(id)
    {
    }

    public Guid TenantId { get; private set; }

    public Guid CompanyId { get; private set; }

    /// <summary>Código del paquete.</summary>
    public string Package { get; private set; } = string.Empty;

    /// <summary>Versión con la que se escribió este valor.</summary>
    public string Version { get; private set; } = string.Empty;

    /// <summary>Uno de <see cref="PackageItemKinds"/>.</summary>
    public string Kind { get; private set; } = string.Empty;

    public string Code { get; private set; } = string.Empty;

    public DateOnly? ValidFrom { get; private set; }

    public DateOnly? ValidTo { get; private set; }

    /// <summary>Objeto JSON.</summary>
    public string Data { get; private set; } = "{}";

    public static CompanyPackageItem Create(Guid companyId, string package, SemanticVersion version, PackageItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(version);
        return new CompanyPackageItem(Guid.CreateVersion7())
        {
            CompanyId = companyId, Package = package, Version = version.ToString(), Kind = item.Kind, Code = item.Code,
            ValidFrom = item.ValidFrom, ValidTo = item.ValidTo, Data = item.Data,
        };
    }

    /// <returns><c>false</c> si ya era igual.</returns>
    public bool Update(SemanticVersion version, PackageItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(version);
        // jsonb no conserva ni los espacios ni el orden de los campos: se compara el contenido.
        if (ValidTo == item.ValidTo && JsonNode.DeepEquals(JsonNode.Parse(Data), JsonNode.Parse(item.Data)))
        {
            return false;
        }

        (Version, ValidTo, Data) = (version.ToString(), item.ValidTo, item.Data);
        return true;
    }
}

/// <summary>Constancia de que los datos de una versión del paquete se aplicaron a una empresa.</summary>
public sealed class CompanyPackageSeed : Entity<Guid>, ITenantOwned
{
    private CompanyPackageSeed(Guid id)
        : base(id)
    {
    }

    public Guid TenantId { get; private set; }

    public Guid CompanyId { get; private set; }

    public string Package { get; private set; } = string.Empty;

    public string Version { get; private set; } = string.Empty;

    /// <summary>Huella del contenido aplicado.</summary>
    public string Checksum { get; private set; } = string.Empty;

    public static CompanyPackageSeed Create(Guid companyId, string package, PackageSeedVersion seed)
    {
        ArgumentNullException.ThrowIfNull(seed);
        return new CompanyPackageSeed(Guid.CreateVersion7())
        {
            CompanyId = companyId, Package = package, Version = seed.Version.ToString(), Checksum = seed.Checksum,
        };
    }

    public void Reapply(string checksum) => Checksum = checksum;
}

/// <summary>
/// Reglas de un paquete tal como se sembraron en el tenant la última vez: es lo que permite distinguir una regla que cambió el
/// tenant de una que cambió el paquete.
/// </summary>
public sealed class SeededRuleSet : Entity<Guid>, ITenantOwned
{
    private SeededRuleSet(Guid id)
        : base(id)
    {
    }

    public Guid TenantId { get; private set; }

    public string Package { get; private set; } = string.Empty;

    /// <summary>Conjunto base que extiende.</summary>
    public string BaseSet { get; private set; } = string.Empty;

    public string Version { get; private set; } = string.Empty;

    /// <summary>JSON con las reglas y las unidades de valor.</summary>
    public string Content { get; private set; } = "{}";

    public static SeededRuleSet Create(string package, string baseSet) =>
        new(Guid.CreateVersion7()) { Package = package, BaseSet = baseSet };

    public void Record(SemanticVersion version, string content)
    {
        ArgumentNullException.ThrowIfNull(version);
        if (Version != version.ToString() || !JsonNode.DeepEquals(JsonNode.Parse(Content), JsonNode.Parse(content)))
        {
            (Version, Content) = (version.ToString(), content);
        }
    }
}
