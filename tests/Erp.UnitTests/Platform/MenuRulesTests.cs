using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.FeatureFlags;
using Erp.BuildingBlocks.Licensing;
using Erp.BuildingBlocks.Menu;
using Erp.BuildingBlocks.Translations;
using Erp.Modules.Platform.Application.Menu;
using Erp.Modules.Platform.Domain.Menu;

namespace Erp.UnitTests.Platform;

/// <summary>Reglas puras del menú: qué se ve, en qué orden, y qué puede declarar un módulo.</summary>
public sealed class MenuRulesTests
{
    private static readonly MenuItem[] Items =
    [
        new() { Code = "sales.section", Module = "sales", SortOrder = 20 },
        new() { Code = "platform.general", Module = "platform", SortOrder = 10 },
        new() { Code = "platform.home", ParentCode = "platform.general", Module = "platform", SortOrder = 1, Route = "/" },
        new() { Code = "sales.orders", ParentCode = "sales.section", Module = "sales", SortOrder = 2, Route = "/orders", Permission = "sales.orders.read" },
        new() { Code = "sales.lots", ParentCode = "sales.section", Module = "sales", SortOrder = 1, Route = "/lots", Feature = "lots" },
        new() { Code = "sales.beta", ParentCode = "sales.section", Module = "sales", SortOrder = 3, Route = "/beta", Flag = "sales.beta" },
    ];

    private static readonly MenuAccess Everything = new(Licensed(["platform", "sales"], ["lots"]), ["sales.orders.read"], ["sales.beta"]);

    [Fact]
    public void Each_parent_is_followed_by_its_children_in_declared_order() =>
        Codes([], Everything).ShouldBe(["platform.general", "platform.home", "sales.section", "sales.lots", "sales.orders", "sales.beta"]);

    [Fact]
    public void An_item_needs_its_module_its_feature_its_permission_and_its_flag()
    {
        Codes([], Everything with { Permissions = [] }).ShouldNotContain("sales.orders");
        Codes([], Everything with { Flags = [] }).ShouldNotContain("sales.beta");
        Codes([], Everything with { Entitlements = Licensed(["platform", "sales"], []) }).ShouldNotContain("sales.lots");
        Codes([], Everything with { Entitlements = Licensed(["platform"], ["lots"]) }).ShouldBe(["platform.general", "platform.home"]);
    }

    [Fact]
    public void A_group_with_nothing_the_user_can_open_is_not_shown() =>
        Codes([], new MenuAccess(Licensed(["platform", "sales"], []), [], [])).ShouldBe(["platform.general", "platform.home"]);

    [Fact]
    public void Hiding_a_group_hides_what_it_contains_but_the_administrator_still_sees_it()
    {
        MenuOverride[] hidden = [MenuOverride.For("sales.section", null, isHidden: true, null)];

        Codes(hidden, Everything).ShouldBe(["platform.general", "platform.home"]);
        MenuTree.ForAdministration(Items, hidden, Everything.Entitlements, Everything.Flags).Count.ShouldBe(Items.Length);
    }

    [Fact]
    public void Items_placed_by_the_administrator_go_first_and_the_rest_keep_their_order()
    {
        MenuOverride[] placed =
        [
            MenuOverride.For("sales.beta", 0, false, null),
            MenuOverride.For("sales.orders", 1, false, null),
            MenuOverride.For("sales.section", 0, false, null),
        ];

        Codes(placed, Everything).ShouldBe(["sales.section", "sales.beta", "sales.orders", "sales.lots", "platform.general", "platform.home"]);
    }

    [Fact]
    public void Reordering_keeps_the_place_of_what_the_administrator_cannot_see()
    {
        // «b» es de un módulo fuera del plan.
        Reorder(["c", "a", "d"]).ShouldBe(["c", "b", "a", "d"]);
        Reorder(["c", "a", "d"], ("d", 0), ("b", 1), ("a", 2), ("c", 3)).ShouldBe(["c", "b", "a", "d"]);
        Reorder(["a", "c", "d"], ("c", 0), ("b", 1), ("a", 2), ("d", 3)).ShouldBe(["a", "b", "c", "d"]);
    }

    [Fact]
    public void Positions_are_not_saved_in_the_declared_order_nor_touched_if_the_order_does_not_change()
    {
        Positions(["a", "c", "d"], ("c", 0), ("b", 1), ("a", 2), ("d", 3)).Values.ShouldAllBe(p => p == null);
        Positions(["a", "c", "d"]).Values.ShouldAllBe(p => p == null);

        var placed = Positions(["a", "c", "d"], ("b", 0));
        (placed["b"], placed["a"], placed["c"], placed["d"]).ShouldBe((0, null, null, null));
    }

    [Fact]
    public void The_version_changes_with_every_change_and_does_not_depend_on_the_order_of_the_rows()
    {
        var first = MenuOverride.For("a.one", 1, false, null);
        var second = MenuOverride.For("a.two", null, true, "Dos");
        var version = MenuTree.VersionOf([first, second]);

        MenuTree.VersionOf([second, first]).ShouldBe(version);
        second.Change(null, true, "Otro").ShouldBeTrue();
        MenuTree.VersionOf([first, second]).ShouldNotBe(version);
        second.Change(null, true, "Otro").ShouldBeFalse();
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("   ", null)]
    [InlineData("  Ventas  ", "Ventas")]
    public void A_custom_name_is_trimmed_and_an_empty_one_means_the_translated_one(string? input, string? expected) =>
        MenuOverride.NormalizeLabel(input).Value.ShouldBe(expected);

    [Fact]
    public void A_custom_name_that_is_too_long_or_has_several_lines_is_rejected()
    {
        MenuOverride.NormalizeLabel(new string('x', MenuOverride.LabelMaxLength)).IsSuccess.ShouldBeTrue();
        MenuOverride.NormalizeLabel(new string('x', MenuOverride.LabelMaxLength + 1)).Error.ShouldBe(MenuErrors.LabelInvalid);
        MenuOverride.NormalizeLabel("a\nb").Error.ShouldBe(MenuErrors.LabelInvalid);
    }

    [Fact]
    public void A_declaration_that_could_not_work_is_rejected_when_the_system_starts()
    {
        Should.NotThrow(() => CatalogOf(Item("a.group"), Item("a.page") with { Parent = "a.group", Permission = "a.page.read" }));

        ShouldBeInvalid("más de una vez", Item("a.page"), Item("a.page"));
        ShouldBeInvalid("no existe", Item("a.page") with { Parent = "a.nothing" });
        ShouldBeInvalid("dentro de sí mismo", Item("a.group") with { Parent = "a.page" }, Item("a.page") with { Parent = "a.group" });
        ShouldBeInvalid("permiso", Item("a.page") with { Permission = "a.page.typo" });
        ShouldBeInvalid("flag", Item("a.page") with { Flag = new FeatureFlagDefinition("a.typo", "x") });
        ShouldBeInvalid("traducción", Item("a.untranslated"));
        ShouldBeInvalid("su padre", Item("a.group"), Item("a.page") with { Parent = "a.group", CanHide = false });
        Should.Throw<ArgumentException>(() => Item("SinModulo"));
    }

    [Theory]
    [InlineData(new[] { "en-US" }, "en-US")]
    [InlineData(new[] { "fr-FR", "en-GB", "es-CO" }, "en-US")]
    [InlineData(new[] { "es-MX" }, "es-CO")]
    [InlineData(new[] { "fr-FR" }, "es-CO")]
    [InlineData(new[] { "*" }, "es-CO")]
    public void The_language_is_the_first_available_one_or_one_of_the_same_family(string[] requested, string expected) =>
        new TranslationCatalog([new("en-US", new Dictionary<string, string>())]).Resolve(requested).ShouldBe(expected);

    [Fact]
    public void A_text_missing_in_a_language_is_taken_from_the_default_one()
    {
        var catalog = new TranslationCatalog(
            [new("es-CO", new Dictionary<string, string> { ["a"] = "Uno" }), new("en-US", new Dictionary<string, string>())]);

        catalog.Find("en-US", "a").ShouldBe("Uno");
        catalog.Find("en-US", "b").ShouldBeNull();
    }

    private static IEnumerable<string> Reorder(string[] order, params (string Code, int Position)[] placed) =>
        Positions(order, placed).OrderBy(p => p.Value ?? int.MaxValue).ThenBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key);

    private static IReadOnlyDictionary<string, int?> Positions(string[] order, params (string Code, int Position)[] placed) =>
        MenuTree.PositionsOf(
            [.. "abcd".Select((letter, index) => new MenuItem { Code = letter.ToString(), SortOrder = index })],
            placed.ToDictionary(p => p.Code, p => MenuOverride.For(p.Code, p.Position, false, null), StringComparer.Ordinal),
            order);

    private static IEnumerable<string> Codes(MenuOverride[] overrides, MenuAccess access) =>
        MenuTree.ForUser(Items, overrides, access).Select(n => n.Item.Code);

    private static TenantEntitlements Licensed(string[] modules, string[] features) => new(modules, features, IncludedLimits.Nothing);

    private static MenuItemDefinition Item(string code) => new(code, 1, "house");

    private static void ShouldBeInvalid(string reason, params MenuItemDefinition[] items) =>
        Should.Throw<InvalidOperationException>(() => CatalogOf(items)).Message.ShouldContain(reason);

    private static MenuItemCatalog CatalogOf(params MenuItemDefinition[] items) => new(
        items,
        new PermissionCatalog([new PermissionDefinition("a.page.read", "x", "a")]),
        new FeatureFlagCatalog([]),
        new TranslationCatalog([new("es-CO", new Dictionary<string, string> { ["menu.a.page"] = "Página", ["menu.a.group"] = "Grupo" })]));
}
