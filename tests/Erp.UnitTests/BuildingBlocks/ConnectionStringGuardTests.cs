using Erp.BuildingBlocks.Persistence;

namespace Erp.UnitTests.BuildingBlocks;

public sealed class ConnectionStringGuardTests
{
    [Fact]
    public void Connection_string_that_keeps_session_state_in_the_pool_is_rejected()
    {
        var error = Should.Throw<InvalidOperationException>(() =>
            PersistenceServiceCollectionExtensions.EnsureSessionIsResetOnClose(
                "Host=localhost;Database=erp_shard_01;Username=erp_app;No Reset On Close=true"));

        error.Message.ShouldContain("app.tenant_id");
    }

    [Theory]
    [InlineData("Host=localhost;Database=erp_shard_01;Username=erp_app")]
    [InlineData("Host=localhost;Database=erp_shard_01;Username=erp_app;No Reset On Close=false")]
    public void Connection_string_with_default_session_reset_is_accepted(string connectionString)
    {
        Should.NotThrow(() => PersistenceServiceCollectionExtensions.EnsureSessionIsResetOnClose(connectionString));
    }
}
