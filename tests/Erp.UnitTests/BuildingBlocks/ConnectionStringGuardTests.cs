using Erp.BuildingBlocks.Persistence;

namespace Erp.UnitTests.BuildingBlocks;

public sealed class ConnectionStringGuardTests
{
    [Fact]
    public void Connection_string_that_keeps_session_state_in_the_pool_is_rejected()
    {
        var error = Should.Throw<InvalidOperationException>(() =>
            PersistenceServiceCollectionExtensions.EnsureSessionStateIsIsolated(
                "Host=localhost;Database=erp_shard_01;Username=erp_app;No Reset On Close=true"));

        error.Message.ShouldContain("app.tenant_id");
    }

    [Fact]
    public void Connection_string_with_multiplexing_is_rejected_because_session_tenant_would_leak()
    {
        var error = Should.Throw<InvalidOperationException>(() =>
            PersistenceServiceCollectionExtensions.EnsureSessionStateIsIsolated(
                "Host=localhost;Database=erp_shard_01;Username=erp_app;Multiplexing=true"));

        error.Message.ShouldContain("Multiplexing");
    }

    [Theory]
    [InlineData("Host=localhost;Database=erp_shard_01;Username=erp_app")]
    [InlineData("Host=localhost;Database=erp_shard_01;Username=erp_app;No Reset On Close=false")]
    [InlineData("Host=localhost;Database=erp_shard_01;Username=erp_app;Multiplexing=false")]
    public void Connection_string_with_isolated_session_state_is_accepted(string connectionString)
    {
        Should.NotThrow(() => PersistenceServiceCollectionExtensions.EnsureSessionStateIsIsolated(connectionString));
    }
}
