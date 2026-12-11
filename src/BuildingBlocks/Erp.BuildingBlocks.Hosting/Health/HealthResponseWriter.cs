using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;

namespace Erp.BuildingBlocks.Hosting.Health;

/// <summary>
/// Respuesta JSON de los endpoints de salud. Los endpoints son anónimos (sondas del orquestador), así que fuera de
/// Development solo se publica el estado de cada check: descripción, datos y errores revelan bases, roles, versiones
/// y hosts internos. El detalle completo queda en los logs.
/// </summary>
internal static class HealthResponseWriter
{
    // Sin escapar tildes: la respuesta es application/json, nunca se inserta en HTML.
    private static readonly JsonWriterOptions Options = new() { Indented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static async Task WriteAsync(HttpContext context, HealthReport report)
    {
        var includeDetails = context.RequestServices.GetRequiredService<IHostEnvironment>().IsDevelopment();
        context.Response.ContentType = "application/json; charset=utf-8";

        await using var json = new Utf8JsonWriter(context.Response.Body, Options);
        json.WriteStartObject();
        json.WriteString("status", report.Status.ToString());
        json.WriteNumber("totalDurationMs", Math.Round(report.TotalDuration.TotalMilliseconds, 1));
        json.WriteStartObject("checks");
        foreach (var (name, entry) in report.Entries)
        {
            json.WriteStartObject(name);
            json.WriteString("status", entry.Status.ToString());
            json.WriteNumber("durationMs", Math.Round(entry.Duration.TotalMilliseconds, 1));
            if (includeDetails && entry.Description is not null)
            {
                json.WriteString("description", entry.Description);
            }

            if (includeDetails && entry.Exception is not null)
            {
                json.WriteString("error", entry.Exception.Message);
            }

            if (includeDetails && entry.Data.Count > 0)
            {
                json.WriteStartObject("data");
                foreach (var (key, value) in entry.Data)
                {
                    json.WriteString(key, Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture));
                }

                json.WriteEndObject();
            }

            json.WriteEndObject();
        }

        json.WriteEndObject();
        json.WriteEndObject();
        await json.FlushAsync(context.RequestAborted);
    }
}
