using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Erp.BuildingBlocks.Hosting.Mail;
using Erp.BuildingBlocks.Mail;
using Erp.IntegrationTests.Support;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.IntegrationTests.Mail;

/// <summary>El envío por SMTP contra el mismo buzón del compose local.</summary>
public sealed class SmtpMailSenderTests : IAsyncLifetime
{
    // Misma imagen que deploy/local/compose.yaml.
    private readonly IContainer _mailpit = new ContainerBuilder("axllent/mailpit:v1.35.0")
        .WithPortBinding(1025, true)
        .WithPortBinding(8025, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(8025).ForPath("/readyz")))
        .Build();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await _mailpit.StartAsync(Ct);

    public ValueTask DisposeAsync() => _mailpit.DisposeAsync();

    [Fact]
    public async Task A_mail_arrives_with_its_sender_name_text_and_exact_attachments()
    {
        using var services = Services(_mailpit.GetMappedPublicPort(1025));
        var file = Encoding.UTF8.GetBytes("<Documento>ñ</Documento>");
        var mail = new OutgoingMail(
            Guid.CreateVersion7(), "Empresa Ñandú", "cliente@example.com", "[SIMULADO] Factura FV-1", "Hola, señor.\r\n",
            [new MailAttachment("FV-1.xml", "application/xml", file)]);

        (await services.GetRequiredService<IMailSender>().SendAsync(mail, Ct)).IsSuccess.ShouldBeTrue();

        using var client = new HttpClient { BaseAddress = new Uri($"http://{_mailpit.Hostname}:{_mailpit.GetMappedPublicPort(8025)}") };
        var received = (await client.GetFromJsonAsync<JsonElement>("/api/v1/messages", Ct)).GetProperty("messages")[0];
        var id = received.GetProperty("ID").GetString();
        var message = await client.GetFromJsonAsync<JsonElement>($"/api/v1/message/{id}", Ct);
        (message.GetProperty("From").GetProperty("Name").GetString(), message.GetProperty("From").GetProperty("Address").GetString())
            .ShouldBe(("Empresa Ñandú", "no-responder@erp.example"));
        message.GetProperty("To")[0].GetProperty("Address").GetString().ShouldBe("cliente@example.com");
        message.GetProperty("Subject").GetString().ShouldBe(mail.Subject);
        message.GetProperty("MessageID").GetString().ShouldBe($"{mail.Id:N}@erp.example");
        message.GetProperty("Text").GetString()!.ShouldContain("Hola, señor.");
        var attachment = message.GetProperty("Attachments")[0];
        attachment.GetProperty("FileName").GetString().ShouldBe("FV-1.xml");
        (await client.GetByteArrayAsync($"/api/v1/message/{id}/part/{attachment.GetProperty("PartID").GetString()}", Ct)).ShouldBe(file);
    }

    [Fact]
    public async Task What_can_be_retried_is_told_apart_from_what_cannot_and_nothing_goes_out_unencrypted_by_default()
    {
        using var services = Services(_mailpit.GetMappedPublicPort(1025));
        var sender = services.GetRequiredService<IMailSender>();
        (await sender.SendAsync(Mail("no es una dirección"), Ct)).Error.ShouldBe(MailErrors.RecipientRejected);

        using var down = Services(1);
        (await down.GetRequiredService<IMailSender>().SendAsync(Mail("a@example.com"), Ct)).Error.ShouldBe(MailErrors.Unavailable);

        // Mailpit no ofrece TLS: con el valor por defecto se niega a enviar.
        using var encrypted = Services(_mailpit.GetMappedPublicPort(1025), encrypted: true);
        (await encrypted.GetRequiredService<IMailSender>().SendAsync(Mail("a@example.com"), Ct)).Error.ShouldBe(MailErrors.Unavailable);
    }

    private static OutgoingMail Mail(string to) => new(Guid.CreateVersion7(), null, to, "Asunto", "Texto", []);

    private ServiceProvider Services(int port, bool encrypted = false)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Mail:Host"] = _mailpit.Hostname,
            ["Mail:Port"] = port.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["Mail:From"] = "no-responder@erp.example",
            ["Mail:TimeoutSeconds"] = "10",
        };
        if (!encrypted)
        {
            settings["Mail:Security"] = "None";
        }

        return new ServiceCollection().AddLogging().AddErpMail(ErpServices.Configuration(settings)).BuildServiceProvider();
    }
}
