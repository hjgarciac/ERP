using System.Globalization;
using System.Net.Mime;
using System.Text;
using Erp.BuildingBlocks.Mail;
using Erp.BuildingBlocks.Translations;
using Erp.Documents.Model;
using Erp.Documents.Rendering;
using Erp.Modules.Localization.Domain;

namespace Erp.Modules.Localization.Application;

/// <summary>Redacta el correo con que se entrega un documento, en el mismo idioma que su PDF.</summary>
internal sealed class DeliveryMail(TranslationCatalog translations)
{
    private const string Language = TranslationCatalog.DefaultLanguage;
    private const string Prefix = "localization.fiscal.mail.";

    /// <summary>Arma el mensaje con el PDF y, si el proveedor lo devolvió, el archivo legal.</summary>
    /// <param name="simulated">Lleva la marca de sin validez fiscal.</param>
    /// <param name="intendedFor">Si va a un buzón de prueba, a quién le habría llegado.</param>
    public OutgoingMail Compose(
        Guid id, string to, string company, string? party, Document document, FiscalSubmission submission, byte[] pdf, bool simulated,
        string? intendedFor)
    {
        var values = new Dictionary<string, string?>
        {
            ["company"] = company,
            ["party"] = party,
            ["type"] = Find(document.DocumentType),
            ["number"] = document.NumberText,
            ["date"] = document.DocumentDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["currency"] = document.CurrencyCode,
            ["total"] = document.Total.ToString("N2", DocumentHtmlRenderer.NumbersOf(translations, Language)),
            ["code"] = submission.UniqueCode,
            ["control"] = submission.ControlNumber,
            ["recipient"] = intendedFor,
        };
        var mark = Find(FiscalPrint.SimulatedKey);
        var body = new StringBuilder();
        if (simulated)
        {
            body.AppendLine(mark).AppendLine();
        }

        if (intendedFor is not null)
        {
            body.AppendLine(Text("redirected")).AppendLine();
        }

        body.AppendLine(Text("greeting")).AppendLine().AppendLine(Text("body"));
        if (submission.UniqueCode is not null)
        {
            body.AppendLine().AppendLine(Text("code"));
        }

        if (submission.ControlNumber is not null)
        {
            body.AppendLine().AppendLine(Text("control_number"));
        }

        body.AppendLine().AppendLine(Text("automatic"));

        var attachments = new List<MailAttachment> { File(MediaTypeNames.Application.Pdf, pdf) };
        if (submission is { Receipt: { } receipt, ReceiptType: { } type })
        {
            attachments.Add(File(type, receipt));
        }

        return new OutgoingMail(id, company, to, (simulated ? $"[{mark}] " : string.Empty) + Text("subject"), body.ToString(), attachments);

        MailAttachment File(string type, byte[] content) =>
            new(FiscalFiles.Name(submission.Number, submission.DocumentId, simulated, type), type, content);

        string Text(string key) => values.Aggregate(
            Find(Prefix + key), (text, value) => text.Replace("{" + value.Key + "}", value.Value ?? "-", StringComparison.Ordinal));
    }

    private string Find(string key) => translations.Find(Language, key) ?? key;
}
