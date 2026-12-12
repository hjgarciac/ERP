namespace Erp.Modules.Platform.Domain.Plans;

/// <summary>
/// Módulo comercial. Su código es el primer segmento de los permisos que declara el módulo de código. El catálogo de planes
/// son datos sembrados por migración: la aplicación solo lo lee.
/// </summary>
public sealed class ProductModule
{
    public string Code { get; init; } = string.Empty;

    public string NameKey { get; init; } = string.Empty;

    /// <summary>Incluido siempre, sin contratarlo: sin él nadie podría administrar el tenant.</summary>
    public bool IsCore { get; init; }

    public int SortOrder { get; init; }
}

/// <summary>Funcionalidad fina de un módulo, que unos planes incluyen y otros no.</summary>
public sealed class ProductFeature
{
    public string Code { get; init; } = string.Empty;

    public string ModuleCode { get; init; } = string.Empty;

    public string NameKey { get; init; } = string.Empty;
}

/// <summary>Plan comercial: módulos, funcionalidades y límites. En los límites, <c>null</c> = a medida (sin límite).</summary>
public sealed class Plan
{
    public Guid Id { get; init; }

    public string Code { get; init; } = string.Empty;

    public string NameKey { get; init; } = string.Empty;

    public int SortOrder { get; init; }

    public int? MaxCompanies { get; init; }

    public int? MaxBranches { get; init; }

    /// <summary>Por mes.</summary>
    public long? IncludedFiscalDocuments { get; init; }

    /// <summary>Usuarios activos por mes. No limita cuántos se crean: solo influye en el precio.</summary>
    public long? IncludedUsers { get; init; }

    public long? IncludedStorageBytes { get; init; }

    public ICollection<PlanModule> Modules { get; } = [];

    public ICollection<PlanFeature> Features { get; } = [];
}

/// <summary>Módulo incluido en un plan.</summary>
public sealed class PlanModule
{
    public Guid PlanId { get; init; }

    public string ModuleCode { get; init; } = string.Empty;
}

/// <summary>Funcionalidad incluida en un plan.</summary>
public sealed class PlanFeature
{
    public Guid PlanId { get; init; }

    public string FeatureCode { get; init; } = string.Empty;
}

/// <summary>Complemento que se contrata aparte del plan, por unidades. Cada unidad suma estas cantidades.</summary>
public sealed class AddOn
{
    public string Code { get; init; } = string.Empty;

    public string NameKey { get; init; } = string.Empty;

    public int SortOrder { get; init; }

    /// <summary>Módulo que habilita, si alguno (p. ej. punto de venta).</summary>
    public string? ModuleCode { get; init; }

    public int ExtraBranches { get; init; }

    public long ExtraFiscalDocuments { get; init; }

    public long ExtraUsers { get; init; }

    public long ExtraStorageBytes { get; init; }
}

/// <summary>Todo el catálogo comercial.</summary>
public sealed record PlanCatalog(
    IReadOnlyList<ProductModule> Modules,
    IReadOnlyList<ProductFeature> Features,
    IReadOnlyList<Plan> Plans,
    IReadOnlyList<AddOn> AddOns);
