using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Erp.DigitalPrinterSimulator;

/// <summary>Cómo se está portando la imprenta.</summary>
internal enum PrinterMode
{
    Normal,

    /// <summary>Contesta que no está disponible y no recibe nada.</summary>
    Outage,

    /// <summary>Recibe el documento y corta la comunicación antes de contestar.</summary>
    LostResponse,
}

/// <summary>Lo que hay que recordar entre un arranque y otro.</summary>
internal sealed class PrinterState
{
    public PrinterMode Mode { get; set; }

    /// <summary>Cuánto tarda en asignar el número de control.</summary>
    public int DelaySeconds { get; set; } = 15;

    /// <summary>En el orden en que llegaron.</summary>
    public List<PrintedDocument> Documents { get; set; } = [];

    /// <summary>Último número de control de cada empresa.</summary>
    public Dictionary<string, int> LastControl { get; set; } = [];

    /// <summary>Número que le toca a cada serie (<see cref="PrinterBook.SeriesOf"/>); la que no está empieza en 1.</summary>
    public Dictionary<string, long> Next { get; set; } = [];
}

/// <summary>
/// Los documentos que ha recibido la imprenta. Se porta como una real en lo que complica integrarla: orden estricto por serie, demora, números de
/// control consecutivos, y lo que no cuadra se rechaza sin gastar número. Las reglas salen de la documentación pública de una imprenta autorizada,
/// pero el formato es inventado.
/// </summary>
internal sealed partial class PrinterBook(TimeProvider clock, string? file)
{
    public const int LastControlNumber = 99_999_999;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>Tipos 02 y 03: corrigen otro documento.</summary>
    private static readonly string[] Notes = ["02", "03"];

    private readonly Lock _lock = new();
    private readonly PrinterState _state = Load(file);

    public PrinterMode Mode => Read(s => s.Mode);

    public int DelaySeconds => Read(s => s.DelaySeconds);

    public IReadOnlyList<PrintedDocument> Latest(int count) => Read(s => s.Documents.AsEnumerable().Reverse().Take(count).ToList());

    public IReadOnlyList<KeyValuePair<string, long>> Series() => Read(s => s.Next.OrderBy(n => n.Key, StringComparer.Ordinal).ToList());

    public void Behave(PrinterMode mode, int delaySeconds) => Write(s =>
    {
        (s.Mode, s.DelaySeconds) = (mode, Math.Clamp(delaySeconds, 0, 3600));
        return true;
    });

    /// <summary>Lo que haría soporte de la imprenta cuando un número no va a llegar nunca: lo da por perdido y sigue.</summary>
    public void Expect(string series, long next) => Write(s => s.Next[series] = Math.Max(next, 1));

    public PrintedDocument? Find(Guid id) => Read(s => s.Documents.Find(d => d.Id == id));

    /// <summary>Repetir un documento que ya tiene no lo duplica: contesta cómo va.</summary>
    public PrinterReply Receive(Guid id, IncomingDocument document) => Write(s =>
    {
        if (s.Documents.Find(d => d.Id == id) is { } known)
        {
            return new PrinterReply(Verdict.Received, known);
        }

        if (Check(document) is { Count: > 0 } wrong)
        {
            return new PrinterReply(Verdict.Rejected, null, [.. wrong]);
        }

        var (issuer, type, number) = (document.Issuer!.Rif!, document.Type!, document.Number!);
        var (series, position) = Split(number)!.Value;
        var key = SeriesOf(issuer, type, series);
        var expected = s.Next.GetValueOrDefault(key, 1);
        if (position > expected)
        {
            return new PrinterReply(
                Verdict.OutOfOrder, null, $"SIM-10: Antes debe llegar el número {series}{expected.ToString(CultureInfo.InvariantCulture)}.");
        }

        if (position < expected)
        {
            return new PrinterReply(Verdict.Rejected, null, $"SIM-11: El número {number} ya se usó o se dio por perdido.");
        }

        if (Notes.Contains(type) && Corrected(s, issuer, document) is { } problem)
        {
            return problem;
        }

        var total = document.Amounts![0];
        var received = new PrintedDocument(
            id, issuer, type, number, document.Customer!.Name ?? document.Customer.Id!,
            string.Create(CultureInfo.InvariantCulture, $"{total.Total:0.00} {total.Currency}"), clock.GetUtcNow());
        s.Documents.Add(received);
        s.Next[key] = expected + 1;
        Assign(s);
        return new PrinterReply(Verdict.Received, received);
    });

    public static string SeriesOf(string issuer, string type, string series) => $"{issuer} {type} {series}".TrimEnd();

    public static string Format(int control) => control.ToString("'00-'00000000", CultureInfo.InvariantCulture);

    private static List<string> Check(IncomingDocument document)
    {
        var wrong = new List<string>();
        Require(document.Issuer?.Rif is { Length: > 0 }, "SIM-01: Falta el RIF de la empresa.");
        Require(document.Type is "01" or "02" or "03", "SIM-02: El tipo de documento no existe.");
        Require(document.Number is { } number && Split(number) is not null, "SIM-03: El número del documento debe terminar en cifras.");
        Require(document.Customer?.Id is { Length: > 0 }, "SIM-04: Falta la identificación del cliente.");
        if (document.Lines is not { Count: > 0 } lines || document.Amounts is not { Count: > 0 } amounts)
        {
            wrong.Add("SIM-05: Faltan las líneas o los totales.");
            return wrong;
        }

        // Cada renglón ya viene redondeado: se admite un céntimo por cada uno.
        var (total, taxes) = (amounts[0], amounts[0].Taxes ?? []);
        Require(Math.Abs(lines.Sum(l => l.Net) - total.Net) <= 0.01m * lines.Count, "SIM-06: Las líneas no suman el total sin impuestos.");
        Require(
            Math.Abs(total.Net + taxes.Sum(t => t.Amount) + total.Rounding - total.Total) <= 0.01m * (taxes.Count + 1),
            "SIM-07: El total no es la suma de la base y los impuestos.");
        return wrong;

        void Require(bool met, string message)
        {
            if (!met)
            {
                wrong.Add(message);
            }
        }
    }

    /// <summary>Lo que impide recibir una nota por el documento que corrige; <c>null</c> = nada.</summary>
    private static PrinterReply? Corrected(PrinterState state, string issuer, IncomingDocument note)
    {
        if (note.Corrects is not [{ Number: { } number } reference, ..])
        {
            return new PrinterReply(Verdict.Rejected, null, "SIM-08: La nota no dice qué documento corrige.");
        }

        // Sin número de control, se acepta: la factura puede ser anterior a la imprenta.
        return reference.ControlNumber is not { } control ||
            state.Documents.Exists(d => d.Issuer == issuer && d.Number == number && d.ControlNumber == control)
                ? null
                : new PrinterReply(Verdict.Rejected, null, $"SIM-09: El documento {number} con número de control {control} no existe.");
    }

    private static (string Series, long Position)? Split(string number)
    {
        var match = Parts().Match(number);
        return match.Success && long.TryParse(match.Groups["position"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var position)
            ? (match.Groups["series"].Value, position)
            : null;
    }

    /// <summary>Por orden de llegada, a los que ya cumplieron la demora.</summary>
    private bool Assign(PrinterState state)
    {
        var now = clock.GetUtcNow();
        var changed = false;
        foreach (var document in state.Documents.Where(d => d.ControlNumber is null))
        {
            var due = document.ReceivedAt.AddSeconds(state.DelaySeconds);
            if (due > now)
            {
                break;
            }

            var control = state.LastControl[document.Issuer] = state.LastControl.GetValueOrDefault(document.Issuer) + 1;
            (document.ControlNumber, document.AssignedAt) = (Format(control), due);
            changed = true;
        }

        return changed;
    }

    private T Read<T>(Func<PrinterState, T> read)
    {
        lock (_lock)
        {
            if (Assign(_state))
            {
                Save();
            }

            return read(_state);
        }
    }

    private T Write<T>(Func<PrinterState, T> change)
    {
        lock (_lock)
        {
            Assign(_state);
            var result = change(_state);
            Save();
            return result;
        }
    }

    /// <summary>En otro archivo y luego se cambia: si el proceso se cae a mitad, queda el anterior.</summary>
    private void Save()
    {
        if (file is not null)
        {
            File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(_state, Json));
            File.Move(file + ".tmp", file, overwrite: true);
        }
    }

    private static PrinterState Load(string? file) =>
        file is not null && File.Exists(file) ? JsonSerializer.Deserialize<PrinterState>(File.ReadAllText(file))! : new PrinterState();

    [GeneratedRegex(@"^(?<series>.*?)(?<position>\d{1,18})$", RegexOptions.CultureInvariant | RegexOptions.Singleline, 1000)]
    private static partial Regex Parts();
}
