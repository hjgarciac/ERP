using System.Collections.Concurrent;
using System.Text;
using Erp.BuildingBlocks.Mail;
using Erp.Documents.Rendering;
using Erp.Modules.Localization;
using Erp.SharedKernel.Results;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Erp.LocalizationConformance;

/// <summary>En lugar del conversor a PDF, el almacenamiento y el servidor de correo. El "PDF" es el HTML, para leerlo en las pruebas.</summary>
internal sealed class FakeDelivery : IHtmlToPdfConverter, IObjectStorage, IMailSender
{
    public const string TestMailbox = "pruebas@erp.example";

    private readonly ConcurrentDictionary<string, byte[]> _files = new(StringComparer.Ordinal);

    public ConcurrentQueue<OutgoingMail> Sent { get; } = new();

    /// <summary>Lo que contesta el servidor de correo.</summary>
    public Result Answer { get; set; } = Result.Success();

    public bool ConverterDown { get; set; }

    public void AddTo(IServiceCollection services)
    {
        services.Configure<DocumentPdfOptions>(o => o.Enabled = true);
        services.Configure<FiscalOptions>(o => o.TestMailbox = TestMailbox);
        services.Replace(ServiceDescriptor.Singleton<IHtmlToPdfConverter>(this));
        services.Replace(ServiceDescriptor.Singleton<IObjectStorage>(this));
        services.Replace(ServiceDescriptor.Singleton<IMailSender>(this));
    }

    public Task<byte[]> ConvertAsync(string html, CancellationToken cancellationToken) =>
        ConverterDown ? throw new HttpRequestException("El conversor no contesta.") : Task.FromResult(Encoding.UTF8.GetBytes(html));

    public async Task PutAsync(string key, Stream content, string contentType, CancellationToken cancellationToken)
    {
        using var copy = new MemoryStream();
        await content.CopyToAsync(copy, cancellationToken);
        _files[key] = copy.ToArray();
    }

    public Task<Stream?> GetAsync(string key, CancellationToken cancellationToken) =>
        Task.FromResult<Stream?>(_files.TryGetValue(key, out var file) ? new MemoryStream(file) : null);

    public Task<Result> SendAsync(OutgoingMail mail, CancellationToken cancellationToken)
    {
        if (Answer.IsSuccess)
        {
            Sent.Enqueue(mail);
        }

        return Task.FromResult(Answer);
    }
}
