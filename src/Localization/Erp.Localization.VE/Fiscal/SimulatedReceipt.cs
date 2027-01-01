using System.Globalization;
using System.Net.Mime;
using System.Text;
using System.Xml.Linq;
using Erp.Localization.Abstractions.Fiscal;

namespace Erp.Localization.VE.Fiscal;

/// <summary>Constancia de un documento aceptado por una imprenta simulada. Dice por todas partes que no vale.</summary>
internal static class SimulatedReceipt
{
    /// <summary>Empieza lo que identifica un documento simulado, para que nadie lo confunda con uno real.</summary>
    public const string Prefix = "SIMULADO-";

    /// <summary>Dentro del archivo y del QR, que no se traducen.</summary>
    private const string Notice = "SIMULADO, SIN VALIDEZ FISCAL";

    /// <summary>Hora legal de Venezuela, sin horario de verano.</summary>
    private static readonly TimeSpan LegalTime = TimeSpan.FromHours(-4);

    public static FiscalReceipt Create(FiscalTracking document, string control, DateTimeOffset assignedAt, string rangeFrom, string rangeTo)
    {
        var code = Prefix + document.UniqueCode;
        var assigned = assignedAt.ToOffset(LegalTime).ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        var xml = new XDocument(new XElement(
            "DocumentoSimulado",
            new XElement("Aviso", Notice),
            new XElement("Tipo", document.DocumentType),
            new XElement("Numero", document.Number),
            new XElement("NumeroControl", control),
            new XElement("FechaAsignacion", assigned),
            new XElement("Codigo", code)));
        return new FiscalReceipt(
            code, $"{Notice}\nNumero: {document.Number}\nControl: {control}", MediaTypeNames.Application.Xml, Encoding.UTF8.GetBytes(xml.ToString()))
        {
            ControlNumber = control,
            Details = new Dictionary<string, string>
            {
                [PrinterDetails.Name] = "Imprenta digital simulada",
                [PrinterDetails.TaxId] = Prefix + "RIF",
                [PrinterDetails.Authorization] = Prefix + "PROVIDENCIA",
                [PrinterDetails.AuthorizationDate] = assigned,
                [PrinterDetails.RangeFrom] = rangeFrom,
                [PrinterDetails.RangeTo] = rangeTo,
                [PrinterDetails.AssignedOn] = assigned,
            },
        };
    }
}
