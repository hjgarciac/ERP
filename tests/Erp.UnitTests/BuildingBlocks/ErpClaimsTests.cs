using System.Security.Claims;
using Erp.BuildingBlocks.Authorization;
using Erp.BuildingBlocks.Hosting.Authentication;

namespace Erp.UnitTests.BuildingBlocks;

public sealed class ErpClaimsTests
{
    [Theory]
    [InlineData("""{"roles":["offline_access","platform-superadmin"]}""", true)]
    [InlineData("""{"roles":["offline_access"]}""", false)]
    [InlineData("""{"roles":"platform-superadmin"}""", false)]
    [InlineData("""["platform-superadmin"]""", false)]
    [InlineData("platform-superadmin", false)]
    [InlineData("{not json", false)]
    public void Realm_role_is_read_only_from_the_roles_array_of_realm_access(string realmAccess, bool expected)
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ErpClaims.RealmAccess, realmAccess)], "test"));

        ErpClaims.HasRealmRole(principal, PlatformPolicies.SuperAdminRole).ShouldBe(expected);
    }

    [Fact]
    public void Missing_principal_or_claim_has_no_role()
    {
        ErpClaims.HasRealmRole(null, PlatformPolicies.SuperAdminRole).ShouldBeFalse();
        ErpClaims.HasRealmRole(new ClaimsPrincipal(new ClaimsIdentity()), PlatformPolicies.SuperAdminRole).ShouldBeFalse();
    }
}
