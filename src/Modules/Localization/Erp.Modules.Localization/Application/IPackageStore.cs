using Erp.Modules.Localization.Domain;

namespace Erp.Modules.Localization.Application;

/// <summary>Lo que ya se aplicó en el tenant actual.</summary>
internal interface IPackageStore
{
    /// <summary>Ejecuta el trabajo en una transacción y guarda. Migrador y worker a la vez: uno detrás de otro.</summary>
    Task<T> ExecuteExclusivelyAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken);

    Task<List<CompanyPackageSeed>> ListSeedsAsync(string package, CancellationToken cancellationToken);

    Task<List<SeededRuleSet>> ListRuleSetsAsync(string package, CancellationToken cancellationToken);

    Task<List<CompanyPackageItem>> ListItemsAsync(Guid companyId, string package, CancellationToken cancellationToken);

    void Add(CompanyPackageSeed seed);

    void Add(SeededRuleSet ruleSet);

    void Add(CompanyPackageItem item);

    void Remove(IEnumerable<CompanyPackageItem> items);
}
