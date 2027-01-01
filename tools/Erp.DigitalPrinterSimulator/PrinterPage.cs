using System.Globalization;
using System.Net;
using System.Text;

namespace Erp.DigitalPrinterSimulator;

/// <summary>La única página: qué llegó, qué número sigue en cada serie y cómo se porta la imprenta.</summary>
internal static class PrinterPage
{
    private const int Shown = 100;

    /// <summary>Hora legal de Venezuela, sin horario de verano.</summary>
    private static readonly TimeSpan LegalTime = TimeSpan.FromHours(-4);

    public static string Render(PrinterBook book, string tokenName, string token)
    {
        var html = new StringBuilder(
            """
            <!DOCTYPE html>
            <html lang="es"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width"><title>Imprenta simulada</title>
            <style>
              body { font: 15px/1.5 system-ui, sans-serif; max-width: 62rem; margin: 2rem auto; padding: 0 1rem; color: #1f2933; }
              h2 { margin-top: 2rem; font-size: 1.1rem; } table { border-collapse: collapse; width: 100%; }
              th, td { text-align: left; padding: .4rem .6rem; border-bottom: 1px solid #d9dee4; } .notice { color: #a30025; font-weight: 600; }
              form { display: flex; gap: .8rem; flex-wrap: wrap; align-items: end; } label { display: grid; } input, select, button { font: inherit; padding: .3rem .5rem; }
              .scroll { overflow-x: auto; }
            </style></head><body>
            <h1>Imprenta digital simulada</h1><p class="notice">SIMULADO, SIN VALIDEZ FISCAL</p>
            """);
        var hidden = $"<input type=\"hidden\" name=\"{Text(tokenName)}\" value=\"{Text(token)}\">";
        html.Append(CultureInfo.InvariantCulture, $"""
            <h2>Cómo se porta</h2>
            <form method="post" action="/behavior">{hidden}
              <label>Respuesta <select name="mode">{Option(PrinterMode.Normal, "Normal")}{Option(PrinterMode.Outage, "No está disponible")}{Option(PrinterMode.LostResponse, "Recibe, pero la respuesta se pierde")}</select></label>
              <label>Segundos en asignar el número de control <input type="number" name="delaySeconds" min="0" max="3600" value="{book.DelaySeconds}"></label>
              <button>Guardar</button>
            </form>
            <h2>Número que sigue en cada serie</h2>
            <p>Cada serie empieza en 1 y los documentos deben llegar en orden. Si un número no va a llegar, escriba el siguiente.</p>
            """);
        foreach (var (series, next) in book.Series())
        {
            html.Append(CultureInfo.InvariantCulture, $"""
                <form method="post" action="/series">{hidden}<input type="hidden" name="series" value="{Text(series)}">
                  <label>{Text(series)} <input type="number" name="next" min="1" value="{next}"></label><button>Cambiar</button></form>
                """);
        }

        html.Append(CultureInfo.InvariantCulture, $"""
            <form method="post" action="/series">{hidden}
              <label>Otra serie (RIF, tipo y prefijo) <input name="series" required placeholder="J123456784 01 FV-"></label>
              <label>Número que sigue <input type="number" name="next" min="1" value="1"></label><button>Agregar</button></form>
            <h2>Últimos documentos</h2><div class="scroll"><table>
            <tr><th>Recibido</th><th>Empresa</th><th>Tipo</th><th>Número</th><th>Cliente</th><th>Total</th><th>N.º de control</th></tr>
            """);
        foreach (var d in book.Latest(Shown))
        {
            html.Append(CultureInfo.InvariantCulture, $"""
                <tr><td>{d.ReceivedAt.ToOffset(LegalTime):dd/MM/yyyy HH:mm:ss}</td><td>{Text(d.Issuer)}</td><td>{Text(d.Type)}</td><td>{Text(d.Number)}</td><td>{Text(d.Customer)}</td><td>{Text(d.Total)}</td><td>{d.ControlNumber ?? "En espera"}</td></tr>
                """);
        }

        return html.Append("</table></div></body></html>").ToString();

        string Option(PrinterMode mode, string name) => $"<option value=\"{mode}\"{(book.Mode == mode ? " selected" : "")}>{name}</option>";
    }

    private static string Text(string value) => WebUtility.HtmlEncode(value);
}
