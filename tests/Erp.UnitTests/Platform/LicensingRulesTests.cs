using Erp.BuildingBlocks.Licensing;
using Erp.BuildingBlocks.Parameters;
using Erp.Modules.Platform.Application.Parameters;
using Erp.Modules.Platform.Application.Subscriptions;
using Erp.Modules.Platform.Domain.Flags;
using Erp.Modules.Platform.Domain.Plans;
using Erp.Modules.Platform.Domain.Subscriptions;
using Erp.SharedKernel.Results;

namespace Erp.UnitTests.Platform;

/// <summary>Reglas puras: derechos en un instante, despliegue de flags y herencia de parámetros.</summary>
public sealed class LicensingRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 3, 15, 12, 0, 0, TimeSpan.Zero);

    private static readonly Plan Small = NewPlan("small", 100, "sales");
    private static readonly Plan Custom = NewPlan("custom", null, "sales", "purchasing");

    private static readonly PlanCatalog Catalog = new(
        [new() { Code = "platform", IsCore = true }, new() { Code = "sales" }, new() { Code = "purchasing" }, new() { Code = "pos" }],
        [new() { Code = "lots", ModuleCode = "sales" }],
        [Small, Custom],
        [new() { Code = "documents", ExtraFiscalDocuments = 1000 }, new() { Code = "register", ModuleCode = "pos" }]);

    [Fact]
    public void Without_a_subscription_only_core_modules_are_available()
    {
        var result = EntitlementCalculator.Calculate(Catalog, new TenantContract([], [], []), Now);

        result.Entitlements.Modules.ShouldBe(["platform"]);
        result.Entitlements.Included.ShouldBe(IncludedLimits.Nothing);
        result.NextChange.ShouldBeNull();
    }

    [Fact]
    public void Plan_add_ons_and_exceptions_in_force_are_added_up_and_the_next_date_that_matters_is_known()
    {
        var contract = new TenantContract(
            [Subscription.Start(Small.Id, Now.AddDays(-30))],
            [
                AddOn("documents", 2, Now.AddDays(-1), null),
                AddOn("documents", 5, Now.AddDays(3), null),
                AddOn("register", 1, Now.AddDays(-1), Now.AddDays(8)),
            ],
            [Exception(null, "lots", Now.AddDays(-1), Now.AddDays(2))]);

        var result = EntitlementCalculator.Calculate(Catalog, contract, Now);

        result.Entitlements.Modules.ShouldBe(["platform", "sales", "pos"], ignoreOrder: true);
        result.Entitlements.Features.ShouldBe(["lots"]);
        result.Entitlements.Included.FiscalDocuments.ShouldBe(2100);
        result.NextChange.ShouldBe(Now.AddDays(2));
        EntitlementCalculator.Calculate(Catalog, contract, Now.AddDays(2)).Entitlements.Features.ShouldBeEmpty("El fin es exclusivo.");
        EntitlementCalculator.Calculate(Catalog, contract, Now.AddDays(3)).Entitlements.Included.FiscalDocuments.ShouldBe(7100);
    }

    [Fact]
    public void Adding_to_an_unlimited_plan_keeps_it_unlimited()
    {
        var contract = new TenantContract([Subscription.Start(Custom.Id, Now)], [AddOn("documents", 1, Now, null)], []);

        EntitlementCalculator.Calculate(Catalog, contract, Now).Entitlements.Included.FiscalDocuments.ShouldBeNull();
    }

    [Fact]
    public void Ending_something_that_has_not_started_leaves_it_without_effect()
    {
        var addOn = AddOn("register", 1, Now.AddDays(5), null);

        addOn.End(Now).IsSuccess.ShouldBeTrue();

        addOn.IsActive(Now.AddDays(5)).ShouldBeFalse();
        addOn.ValidTo.ShouldBe(addOn.ValidFrom);
    }

    [Fact]
    public void Exceptions_need_a_single_target_a_reason_and_a_future_end()
    {
        Create("pos", null, "Prueba", Now.AddDays(1)).IsSuccess.ShouldBeTrue();
        Create("pos", "lots", "Prueba", Now.AddDays(1)).Error.ShouldBe(SubscriptionErrors.ExceptionTargetInvalid);
        Create(null, null, "Prueba", Now.AddDays(1)).Error.ShouldBe(SubscriptionErrors.ExceptionTargetInvalid);
        Create("pos", null, "  ", Now.AddDays(1)).Error.ShouldBe(SubscriptionErrors.ReasonInvalid);
        Create("pos", null, "Prueba", null).Error.ShouldBe(SubscriptionErrors.PeriodInvalid);
        Create("pos", null, "Prueba", Now).Error.ShouldBe(SubscriptionErrors.PeriodInvalid);

        static Result<EntitlementGrant> Create(string? module, string? feature, string reason, DateTimeOffset? to) =>
            EntitlementGrant.Create(module, feature, reason, null, to, Now);
    }

    [Fact]
    public void Raising_the_rollout_only_adds_tenants_and_reaches_about_the_requested_share()
    {
        const string Flag = "sales.new_editor";
        var tenants = Enumerable.Range(0, 5000).Select(_ => Guid.NewGuid()).ToList();

        var at20 = tenants.Where(t => FlagRollout.IsEnabled(Flag, t, 20, null)).ToHashSet();
        var at50 = tenants.Where(t => FlagRollout.IsEnabled(Flag, t, 50, null)).ToHashSet();

        at20.IsSubsetOf(at50).ShouldBeTrue();
        at20.Count.ShouldBeInRange(800, 1200);
        tenants.ShouldAllBe(t => !FlagRollout.IsEnabled(Flag, t, 0, null) && FlagRollout.IsEnabled(Flag, t, 100, null));
        tenants.ShouldAllBe(t => FlagRollout.IsEnabled(Flag, t, 0, true) && !FlagRollout.IsEnabled(Flag, t, 100, false));
    }

    [Fact]
    public void The_most_specific_parameter_value_wins_and_other_branches_do_not_count()
    {
        var (company, branch) = (Guid.NewGuid(), Guid.NewGuid());
        Value[] all = [new("tenant"), new("company", company), new("branch", null, branch), new("other", null, Guid.NewGuid())];

        Resolve(all, company, branch).ShouldBe("branch");
        Resolve(all, company, Guid.NewGuid()).ShouldBe("company");
        Resolve(all, Guid.NewGuid(), null).ShouldBe("tenant");
        Resolve(all[1..], null, null).ShouldBeNull();

        static string? Resolve(Value[] values, Guid? company, Guid? branch) =>
            ParameterResolution.Resolve(values, v => v.Company, v => v.Branch, company, branch)?.Text;
    }

    [Fact]
    public void Parameter_values_are_validated_and_normalized_independently_of_the_culture()
    {
        var rate = ParameterDefinition.DecimalNumber("sales.discount.maximum", 5.5m, ParameterLevel.Branch, 0, 100);
        var mode = ParameterDefinition.Choice("sales.invoice.mode", "draft", ParameterLevel.Tenant, "draft", "direct");

        rate.Normalize("12.50").ShouldBe("12.50");
        rate.Normalize("12,50").ShouldBeNull();
        rate.Normalize("100.01").ShouldBeNull();
        rate.Read("no es un número").ShouldBe(5.5m, "Un valor que dejó de ser válido no rompe a quien lo lee.");
        mode.Normalize("DIRECT").ShouldBeNull();
        Should.Throw<ArgumentException>(() => ParameterDefinition.Choice("sales.invoice.mode", "nunca", ParameterLevel.Tenant, "draft"));
        Should.Throw<ArgumentException>(() => ParameterDefinition.Boolean("sinmodulo", true, ParameterLevel.Tenant));
    }

    private static Plan NewPlan(string code, long? documents, params string[] modules)
    {
        var plan = new Plan { Id = Guid.NewGuid(), Code = code, IncludedFiscalDocuments = documents };
        foreach (var module in modules)
        {
            plan.Modules.Add(new PlanModule { PlanId = plan.Id, ModuleCode = module });
        }

        return plan;
    }

    private static TenantAddOn AddOn(string code, int quantity, DateTimeOffset from, DateTimeOffset? to) =>
        TenantAddOn.Create(code, quantity, from, to, Now).Value;

    private static EntitlementGrant Exception(string? module, string? feature, DateTimeOffset from, DateTimeOffset to) =>
        EntitlementGrant.Create(module, feature, "Prueba", from, to, Now).Value;

    private sealed record Value(string Text, Guid? Company = null, Guid? Branch = null);
}
