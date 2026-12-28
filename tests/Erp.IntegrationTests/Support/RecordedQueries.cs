using System.Collections.Concurrent;
using System.Diagnostics;

namespace Erp.IntegrationTests.Support;

/// <summary>Cuenta las sentencias que manda a PostgreSQL un trabajo: sirve para probar que no crecen con la cantidad de datos.</summary>
public static class RecordedQueries
{
    private const string NpgsqlSource = "Npgsql";

    public static async Task<int> CountAsync(Func<Task> work) => (await RecordAsync(work)).Count;

    /// <summary>Las sentencias mismas, para contar solo las de una tabla.</summary>
    public static async Task<IReadOnlyCollection<string>> RecordAsync(Func<Task> work)
    {
        ArgumentNullException.ThrowIfNull(work);

        // Otras pruebas corren a la vez: solo cuentan las que cuelgan de esta traza.
        var trace = ActivityTraceId.CreateRandom();
        var statements = new ConcurrentQueue<string>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == NpgsqlSource,
            Sample = (ref options) => options.TraceId == trace ? ActivitySamplingResult.AllData : ActivitySamplingResult.None,
            ActivityStopped = activity =>
            {
                // Avisa también de las que hizo crear otro oyente: la telemetría de la aplicación u otra prueba que cuenta a la vez.
                if (activity.TraceId == trace)
                {
                    statements.Enqueue((activity.GetTagItem("db.query.text") ?? activity.GetTagItem("db.statement"))?.ToString() ?? string.Empty);
                }
            },
        };
        ActivitySource.AddActivityListener(listener);

        var previous = Activity.Current;
        using var root = new Activity("test").SetParentId(trace, ActivitySpanId.CreateRandom()).Start();
        try
        {
            await work();
        }
        finally
        {
            root.Stop();
            Activity.Current = previous;
        }

        return statements;
    }
}
