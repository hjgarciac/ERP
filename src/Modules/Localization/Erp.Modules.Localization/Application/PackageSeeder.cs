using System.Text.Json;
using Erp.Documents.Taxes;
using Erp.Localization.Abstractions.Companies;
using Erp.Localization.Abstractions.Packages;
using Erp.Localization.Abstractions.Taxes;
using Erp.Modules.Localization.Contracts;
using Erp.Modules.Localization.Domain;
using Erp.Modules.Rules.Contracts;
using Erp.Rules;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Localization.Application;

/// <summary>
/// Las reglas son del tenant y van una vez por paquete, con la versión más alta que tenga activa alguna empresa: cada regla
/// lleva su vigencia, así que sirven igual a las que aún no han subido de versión. Lo demás se guarda por empresa.
/// </summary>
internal sealed class PackageSeeder(IPackageStore store, LocalizationRegistry registry, ICompanyProfiles companies, IRuleSeeder rules)
    : IPackageSeeder
{
    /// <summary>Tipo de reglas de cada conjunto base.</summary>
    private static readonly Dictionary<string, string> Definitions = new(StringComparer.Ordinal)
    {
        [TaxRuleBaseSets.Documents] = TaxRules.Definition.Key,
        [TaxRuleBaseSets.Payments] = "receivables.payment_taxes",
    };

    public Task<IReadOnlyList<CompanySeedReport>> SeedAsync(CancellationToken cancellationToken) =>
        store.ExecuteExclusivelyAsync<IReadOnlyList<CompanySeedReport>>(
            async ct =>
            {
                var reports = new List<CompanySeedReport>();
                var active = (await companies.ListAsync(ct)).Where(c => c.Package is not null).ToList();
                foreach (var group in active.GroupBy(c => c.Package!.Code, StringComparer.Ordinal))
                {
                    reports.AddRange(await SeedPackageAsync(group.Key, [.. group], ct));
                }

                return reports;
            },
            cancellationToken);

    private async Task<IReadOnlyList<CompanySeedReport>> SeedPackageAsync(
        string code, IReadOnlyList<CompanyProfile> group, CancellationToken cancellationToken)
    {
        if (registry.Find(code) is not { } package)
        {
            return [.. group.Select(c => Report(c, PackageSeedStatus.Failed, [], LocalizationErrors.PackageNotInstalled))];
        }

        var applied = await store.ListSeedsAsync(code, cancellationToken);
        if (package.Seeds.FirstOrDefault(s => s.Version.Major > 0 && applied.Any(a => IsSame(a, s) && a.Checksum != s.Checksum)) is { } edited)
        {
            var error = PackageSeedErrors.SeedEdited.With("version", edited.Version.ToString());
            return [.. group.Select(c => Report(c, PackageSeedStatus.Failed, [], error))];
        }

        var seeded = await SeedRulesAsync(package, group.Max(c => c.Package!.Version)!, cancellationToken);
        if (seeded.IsFailure)
        {
            return [.. group.Select(c => Report(c, PackageSeedStatus.Failed, [], seeded.Error))];
        }

        var reports = new List<CompanySeedReport>(group.Count);
        foreach (var company in group)
        {
            var changed = await ApplyItemsAsync(company, package, applied, cancellationToken);
            var status = seeded.Value.Outcome switch
            {
                RuleSeedOutcome.DraftOpen => PackageSeedStatus.RulesPending,
                RuleSeedOutcome.Published => PackageSeedStatus.Applied,
                _ => changed ? PackageSeedStatus.Applied : PackageSeedStatus.Unchanged,
            };
            reports.Add(Report(company, status, seeded.Value.Kept, null));
        }

        return reports;
    }

    private async Task<bool> ApplyItemsAsync(
        CompanyProfile company, LocalizationPackage package, List<CompanyPackageSeed> applied, CancellationToken cancellationToken)
    {
        var (code, version) = (package.Manifest.Code, company.Package!.Version);
        var changed = false;
        foreach (var seed in package.Seeds.Where(s => s.Version <= version))
        {
            var record = applied.Find(a => a.CompanyId == company.Id && IsSame(a, seed));
            if (record is null)
            {
                store.Add(CompanyPackageSeed.Create(company.Id, code, seed));
                changed = true;
            }
            else if (record.Checksum != seed.Checksum)
            {
                record.Reapply(seed.Checksum);
                changed = true;
            }
        }

        var stored = await store.ListItemsAsync(company.Id, code, cancellationToken);
        var pending = stored.ToDictionary(i => (i.Kind, i.Code, i.ValidFrom));
        foreach (var item in package.DataAt(version).ToItems())
        {
            if (pending.Remove((item.Kind, item.Code, item.ValidFrom), out var existing))
            {
                changed |= existing.Update(version, item);
            }
            else
            {
                store.Add(CompanyPackageItem.Create(company.Id, code, version, item));
                changed = true;
            }
        }

        store.Remove(pending.Values);
        return changed || pending.Count > 0;
    }

    private async Task<Result<RuleSeedResult>> SeedRulesAsync(
        LocalizationPackage package, SemanticVersion version, CancellationToken cancellationToken)
    {
        var code = package.Manifest.Code;
        var data = package.DataAt(version);
        var history = await store.ListRuleSetsAsync(code, cancellationToken);
        var (outcome, kept) = (RuleSeedOutcome.Unchanged, new List<string>());
        foreach (var baseSet in TaxRuleBaseSets.All)
        {
            var last = history.Find(s => s.BaseSet == baseSet);
            var wanted = SeededContent.From(data, baseSet);

            // Sin reglas en esta versión: lo publicado antes se queda para los documentos que lo usaron.
            if (wanted.Rules.Count == 0 || (last is not null && SemanticVersion.Parse(last.Version) > version))
            {
                continue;
            }

            var previous = last is null ? SeededContent.Empty : SeededContent.Parse(last.Content);
            var ruleSet = TaxRuleBaseSets.ForPackage(baseSet, code);
            var result = await rules.SeedAsync(
                new RuleSeedRequest(
                    ruleSet, ruleSet, Definitions[baseSet], wanted.Rules, previous.Rules, wanted.Units, previous.Units, $"{code} {version}"),
                cancellationToken);
            if (result.IsFailure)
            {
                return result;
            }

            kept.AddRange(result.Value.Kept);
            if (result.Value.Outcome == RuleSeedOutcome.DraftOpen)
            {
                outcome = RuleSeedOutcome.DraftOpen;
                continue;
            }

            if (outcome == RuleSeedOutcome.Unchanged)
            {
                outcome = result.Value.Outcome;
            }

            if (last is null)
            {
                last = SeededRuleSet.Create(code, baseSet);
                store.Add(last);
            }

            last.Record(version, wanted.ToJson());
        }

        return Result.Success(new RuleSeedResult(outcome, [.. kept.Distinct(StringComparer.Ordinal)]));
    }

    private static bool IsSame(CompanyPackageSeed applied, PackageSeedVersion seed) => applied.Version == seed.Version.ToString();

    private static CompanySeedReport Report(CompanyProfile company, PackageSeedStatus status, IReadOnlyList<string> kept, Error? error) =>
        new(company.Id, company.Package!.Code, company.Package.Version.ToString(), status, kept, error);

    /// <summary>Reglas y unidades de un conjunto, como se guardan para compararlas la próxima vez.</summary>
    private sealed record SeededContent(IReadOnlyList<SeededRule> Rules, IReadOnlyList<ValueUnit> Units)
    {
        public static readonly SeededContent Empty = new([], []);

        public static SeededContent From(PackageData data, string baseSet) => new(
            [
                .. data.Rules.Where(r => r.Set == baseSet).Select(r => new SeededRule(
                    r.Code, r.Description, r.Priority, r.Combination, r.ValidFrom, r.ValidTo, r.Condition, r.Outcome)),
            ],
            [.. data.ValueUnits.Select(u => new ValueUnit(u.Code, u.ValidFrom, u.ValidTo, u.Value, u.Rate))]);

        public static SeededContent Parse(string json) => JsonSerializer.Deserialize<SeededContent>(json)!;

        public string ToJson() => JsonSerializer.Serialize(this);
    }
}

internal static class PackageSeedErrors
{
    public static readonly Error SeedEdited = Error.Conflict(
        "localization.seed_edited", "Los datos de una versión ya aplicada del paquete cambiaron: los cambios van en una versión nueva.");
}
