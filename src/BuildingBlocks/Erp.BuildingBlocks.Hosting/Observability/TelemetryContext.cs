using System.Diagnostics;
using System.Text;
using Erp.BuildingBlocks.Diagnostics;
using OpenTelemetry;
using OpenTelemetry.Logs;

namespace Erp.BuildingBlocks.Hosting.Observability;

/// <summary>
/// Pone <c>tenant_id</c> y <c>correlation_id</c> en todas las trazas: quien establece el tenant marca la suya
/// (<see cref="ErpTelemetry.TagTenant"/>) y de ella los heredan las consultas SQL, llamadas HTTP y mensajes que ocurren dentro. También quita
/// lo que podría identificar a una persona.
/// </summary>
internal sealed class ActivityContextProcessor : BaseProcessor<Activity>
{
    /// <summary>Lo ponen las instrumentaciones estándar: junto con la hora y la ruta puede señalar a una persona.</summary>
    private static readonly string[] Personal = ["user_agent.original", "client.address", "enduser.id"];

    public override void OnStart(Activity data) => Inherit(data);

    public override void OnEnd(Activity data)
    {
        // El tenant pudo establecerse con la traza ya abierta (p. ej. dentro del envío de un mensaje).
        Inherit(data);
        foreach (var tag in Personal)
        {
            if (data.GetTagItem(tag) is not null)
            {
                data.SetTag(tag, null);
            }
        }
    }

    private static void Inherit(Activity activity)
    {
        Inherit(activity, ErpTelemetry.TenantId);
        Inherit(activity, ErpTelemetry.CorrelationId);
    }

    private static void Inherit(Activity activity, string tag)
    {
        if (activity.GetTagItem(tag) is null && ErpTelemetry.Find(activity.Parent, tag) is { } value)
        {
            activity.SetTag(tag, value);
        }
    }
}

/// <summary>
/// Completa cada log con el tenant y la correlación de la traza en curso cuando su alcance no los trae (p. ej. los de Wolverine al fallar un
/// handler) y tapa los correos que hayan llegado al mensaje: son la única defensa si una librería o una excepción los escribe.
/// </summary>
internal sealed class LogContextProcessor : BaseProcessor<LogRecord>
{
    public const string Redacted = "[correo]";

    public override void OnEnd(LogRecord data)
    {
        var attributes = new List<KeyValuePair<string, object?>>(data.Attributes ?? []);
        var changed = false;
        for (var i = 0; i < attributes.Count; i++)
        {
            if (attributes[i].Value is string text && text.Contains('@', StringComparison.Ordinal) && attributes[i].Key != "{OriginalFormat}")
            {
                attributes[i] = new(attributes[i].Key, RedactEmails(text));
                changed = true;
            }
        }

        if (data.FormattedMessage is { } message && message.Contains('@', StringComparison.Ordinal))
        {
            data.FormattedMessage = RedactEmails(message);
        }

        changed |= Complete(data, attributes, ErpTelemetry.TenantId);
        changed |= Complete(data, attributes, ErpTelemetry.CorrelationId);
        if (changed)
        {
            data.Attributes = attributes;
        }
    }

    private static bool Complete(LogRecord record, List<KeyValuePair<string, object?>> attributes, string tag)
    {
        if (ErpTelemetry.Find(Activity.Current, tag) is not { } value)
        {
            return false;
        }

        var search = new ScopeSearch(tag);
        record.ForEachScope(
            static (scope, state) =>
            {
                foreach (var item in scope)
                {
                    state.Found |= item.Key == state.Tag;
                }
            },
            search);
        if (search.Found)
        {
            return false;
        }

        attributes.Add(new(tag, value));
        return true;
    }

    /// <summary>
    /// Tapa cada <c>usuario@dominio.algo</c>. A mano y no con una expresión regular: pasa por todo mensaje con una arroba, y los de SQL traen
    /// una por parámetro. Así su costo es proporcional al largo y no puede agotar un tiempo máximo, que haría fallar a quien escribe el log.
    /// </summary>
    internal static string RedactEmails(string text)
    {
        StringBuilder? result = null;
        var copied = 0;
        for (var at = text.IndexOf('@', StringComparison.Ordinal); at >= 0; at = text.IndexOf('@', at + 1))
        {
            var start = at;
            while (start > copied && IsUser(text[start - 1]))
            {
                start--;
            }

            if (start == at || DomainEnd(text, at + 1) is not { } end)
            {
                continue;
            }

            (result ??= new StringBuilder(text.Length)).Append(text, copied, start - copied).Append(Redacted);
            copied = end;
            at = end - 1;
        }

        return result is null ? text : result.Append(text, copied, text.Length - copied).ToString();
    }

    /// <summary>Dónde acaba el dominio que empieza ahí; <c>null</c> si no tiene al menos un punto entre dos partes.</summary>
    private static int? DomainEnd(string text, int start)
    {
        var end = LabelEnd(text, start);
        int? domain = null;
        while (end > start && end < text.Length && text[end] == '.' && LabelEnd(text, end + 1) is var next && next > end + 1)
        {
            domain = end = next;
        }

        return domain;
    }

    private static int LabelEnd(string text, int start)
    {
        while (start < text.Length && IsDomain(text[start]))
        {
            start++;
        }

        return start;
    }

    private static bool IsDomain(char value) => char.IsAsciiLetterOrDigit(value) || value == '-';

    private static bool IsUser(char value) => IsDomain(value) || value is '.' or '_' or '%' or '+';

    private sealed class ScopeSearch(string tag)
    {
        public string Tag { get; } = tag;

        public bool Found { get; set; }
    }
}
