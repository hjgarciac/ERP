using System.Diagnostics;
using Erp.BuildingBlocks.Diagnostics;
using Erp.BuildingBlocks.Hosting.Observability;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Trace;

namespace Erp.UnitTests.BuildingBlocks;

/// <summary>Toda traza y todo log dicen de qué tenant y de qué petición son, y ninguno lleva datos de una persona.</summary>
public sealed class TelemetryContextTests : IDisposable
{
    private readonly string _name = $"Erp.Tests.{Guid.NewGuid():N}";
    private readonly ActivitySource _source;
    private readonly TracerProvider _tracing;

    public TelemetryContextTests()
    {
        _source = new ActivitySource(_name);
        _tracing = Sdk.CreateTracerProviderBuilder().AddProcessor(new ActivityContextProcessor()).AddSource(_name).Build();
    }

    public void Dispose()
    {
        _tracing.Dispose();
        _source.Dispose();
    }

    [Fact]
    public void What_happens_inside_a_trace_inherits_its_tenant_and_correlation()
    {
        var tenant = Guid.CreateVersion7();
        using var request = _source.StartActivity("petición");
        ErpTelemetry.TagTenant(tenant);
        ErpTelemetry.TagCorrelation("soporte-1");
        using var command = _source.StartActivity("consulta");
        using var nested = _source.StartActivity("anidada");

        foreach (var activity in new[] { command, nested })
        {
            activity!.GetTagItem(ErpTelemetry.TenantId).ShouldBe(tenant.ToString());
            activity.GetTagItem(ErpTelemetry.CorrelationId).ShouldBe("soporte-1");
        }
    }

    [Fact]
    public void A_trace_opened_before_the_tenant_was_known_gets_it_when_it_ends()
    {
        using var request = _source.StartActivity("petición");
        var early = _source.StartActivity("temprana")!;
        request!.SetTag(ErpTelemetry.TenantId, "tenant");

        early.Stop();

        early.GetTagItem(ErpTelemetry.TenantId).ShouldBe("tenant");
    }

    [Fact]
    public void A_trace_does_not_keep_what_identifies_a_person()
    {
        var request = _source.StartActivity("petición")!;
        request.SetTag("user_agent.original", "Mozilla/5.0").SetTag("client.address", "203.0.113.7").SetTag("http.route", "/api/v1/x");

        request.Stop();

        request.TagObjects.Select(t => t.Key).ShouldBe(["http.route"]);
    }

    [Fact]
    public void A_scope_opened_inside_a_request_keeps_its_correlation()
    {
        using var request = _source.StartActivity("petición");
        ErpTelemetry.TagCorrelation("soporte-2");
        using var nested = _source.StartActivity("trabajo");

        new RequestInfo().CorrelationId.ShouldBe("soporte-2");
    }

    [Fact]
    public void A_log_without_scope_takes_the_context_of_the_trace_and_one_with_scope_is_not_repeated()
    {
        var logs = Log(logger =>
        {
            using var request = _source.StartActivity("petición");
            ErpTelemetry.TagTenant(Guid.Empty);
#pragma warning disable CA1848, CA2254 // Registro de prueba.
            logger.LogWarning("sin alcance");
            using (logger.BeginScope(new Dictionary<string, object> { [ErpTelemetry.TenantId] = "del alcance" }))
            {
                logger.LogWarning("con alcance");
            }
#pragma warning restore CA1848, CA2254
        });

        logs[0].Attributes.ShouldContainKeyAndValue(ErpTelemetry.TenantId, Guid.Empty.ToString());
        logs[1].Attributes.ShouldNotContainKey(ErpTelemetry.TenantId);
    }

    [Fact]
    public void An_email_never_leaves_in_a_log()
    {
#pragma warning disable CA1848 // Registro de prueba.
        var log = Log(logger => logger.LogWarning("Falló el envío a {Recipient}", "ana.perez+erp@correo.example.com")).ShouldHaveSingleItem();
#pragma warning restore CA1848

        log.Message.ShouldBe("Falló el envío a [correo]");
        log.Attributes["Recipient"].ShouldBe("[correo]");
    }

    [Theory]
    [InlineData("ana@example.com", "[correo]")]
    [InlineData("De <ana@example.com>, para luis_2%x@sub.example-1.com.", "De <[correo]>, para [correo].")]
    [InlineData("a@b.co@c.com", "[correo]@c.com")]
    [InlineData("WHERE tenant_id = @p0 AND id = ANY (@p1) AND c.code=@p2", "WHERE tenant_id = @p0 AND id = ANY (@p1) AND c.code=@p2")]
    [InlineData("usuario@localhost, @example.com, a@.com, a@b., @", "usuario@localhost, @example.com, a@.com, a@b., @")]
    public void Only_emails_are_redacted(string text, string expected) => LogContextProcessor.RedactEmails(text).ShouldBe(expected);

    [Fact]
    public void Redacting_a_very_long_message_never_fails_the_caller()
    {
        var text = new string('a', 2_000_000) + " " + string.Concat(Enumerable.Repeat("@p0, ", 200_000));

        LogContextProcessor.RedactEmails(text).ShouldBeSameAs(text);
    }

    private static List<CapturedLog> Log(Action<ILogger> write)
    {
        var captured = new List<CapturedLog>();
        using (var factory = LoggerFactory.Create(builder => builder.AddOpenTelemetry(options =>
        {
            options.IncludeScopes = true;
            options.IncludeFormattedMessage = true;
            options.AddProcessor(new LogContextProcessor());
            options.AddProcessor(new Capture(captured));
        })))
        {
            write(factory.CreateLogger("prueba"));
        }

        return captured;
    }

    private sealed record CapturedLog(string? Message, IReadOnlyDictionary<string, object?> Attributes);

    private sealed class Capture(List<CapturedLog> into) : BaseProcessor<LogRecord>
    {
        public override void OnEnd(LogRecord data) =>
            into.Add(new CapturedLog(data.FormattedMessage, (data.Attributes ?? []).ToDictionary(a => a.Key, a => a.Value)));
    }
}
