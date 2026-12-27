using System.Diagnostics;

namespace Erp.IntegrationTests.Support;

public sealed class RecordedQueriesTests
{
    [Fact]
    public async Task Queries_of_other_traces_are_not_recorded_even_if_someone_else_is_listening_to_them()
    {
        using var npgsql = new ActivitySource("Npgsql");

        // Como la telemetría de la aplicación u otra prueba que cuenta a la vez: hace que existan también las consultas ajenas.
        using var everyone = new ActivityListener
        {
            ShouldListenTo = source => source == npgsql,
            Sample = (ref _) => ActivitySamplingResult.AllData,
        };
        ActivitySource.AddActivityListener(everyone);

        var recorded = await RecordedQueries.RecordAsync(() =>
        {
            Query("propia", default);
            Query("ajena", new ActivityContext(ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom(), ActivityTraceFlags.Recorded));
            return Task.CompletedTask;
        });

        recorded.ShouldBe(["propia"]);

        void Query(string sql, ActivityContext parent)
        {
            using var activity = npgsql.StartActivity("consulta", ActivityKind.Client, parent);
            activity.ShouldNotBeNull().SetTag("db.query.text", sql);
        }
    }
}
