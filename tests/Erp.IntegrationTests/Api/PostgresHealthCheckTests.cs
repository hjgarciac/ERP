using Erp.BuildingBlocks.Hosting.Health;
using Erp.IntegrationTests.Support;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;

namespace Erp.IntegrationTests.Api;

/// <summary>
/// El check de PostgreSQL es la red de seguridad contra desplegar la app con un rol que ignora RLS.
/// </summary>
public sealed class PostgresHealthCheckTests(PostgresFixture fixture)
{
    private const string BusinessCheck = "postgres-business";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Application_role_subject_to_rls_is_healthy()
    {
        var entry = await RunBusinessCheckAsync(fixture.AppConnectionString);

        entry.Status.ShouldBe(HealthStatus.Healthy, entry.Description);
        entry.Data["user"].ShouldBe(PostgresFixture.AppRole);
    }

    [Fact]
    public async Task Superuser_connection_is_unhealthy_because_it_bypasses_rls()
    {
        // El usuario por defecto del contenedor de pruebas es superusuario.
        var entry = await RunBusinessCheckAsync(fixture.OwnerConnectionString);

        entry.Status.ShouldBe(HealthStatus.Unhealthy);
        entry.Description.ShouldNotBeNull().ShouldContain("RLS");
    }

    private static async Task<HealthReportEntry> RunBusinessCheckAsync(string businessConnectionString)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Erp"] = businessConnectionString,
                ["ConnectionStrings:Platform"] = businessConnectionString,
                ["ConnectionStrings:Redis"] = "127.0.0.1:1,abortConnect=false",
                ["ConnectionStrings:RabbitMq"] = "amqp://unused:unused@127.0.0.1:1/",
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IHostEnvironment>(new HostingEnvironment { ApplicationName = "tests" });
        services.AddHealthChecks().AddErpInfrastructureChecks(configuration);
        await using var provider = services.BuildServiceProvider();

        var report = await provider.GetRequiredService<HealthCheckService>()
            .CheckHealthAsync(registration => registration.Name == BusinessCheck, Ct);
        return report.Entries[BusinessCheck];
    }
}
