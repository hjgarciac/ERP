using Erp.BuildingBlocks.Mail;
using Erp.SharedKernel.Results;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;

namespace Erp.BuildingBlocks.Hosting.Mail;

/// <summary>Cómo se cifra la conexión con el servidor de correo.</summary>
public enum MailSecurity
{
    /// <summary>Pasa a TLS después de conectar (puerto 587); si el servidor no lo admite, no se envía.</summary>
    StartTls = 1,

    /// <summary>TLS desde el principio (puerto 465).</summary>
    Tls = 2,

    /// <summary>Sin cifrar: solo para el buzón local de desarrollo.</summary>
    None = 3,
}

/// <summary>Sección <c>Mail</c>. La clave llega por la configuración segura del despliegue, nunca por un archivo del repositorio.</summary>
public sealed class MailOptions
{
    public const string SectionName = "Mail";

    /// <summary>Vacío = no se envía correo.</summary>
    public string? Host { get; set; }

    public int Port { get; set; } = 587;

    public MailSecurity Security { get; set; } = MailSecurity.StartTls;

    /// <summary>Vacío = sin autenticación.</summary>
    public string? User { get; set; }

    public string? Password { get; set; }

    /// <summary>Dirección de la que sale todo.</summary>
    public string? From { get; set; }

    public int TimeoutSeconds { get; set; } = 30;

    internal bool IsValid =>
        string.IsNullOrWhiteSpace(Host) ||
        (Port is > 0 and <= 65535 && TimeoutSeconds is >= 1 and <= 300 && Enum.IsDefined(Security) && MailboxAddress.TryParse(From, out _) &&
            // Una clave nunca viaja sin cifrar.
            (Security != MailSecurity.None || string.IsNullOrWhiteSpace(User)));
}

public static class MailServiceCollectionExtensions
{
    /// <summary>Envío por SMTP, si la sección <c>Mail</c> tiene un servidor. Va después de registrar los módulos.</summary>
    public static IServiceCollection AddErpMail(this IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var section = configuration.GetSection(MailOptions.SectionName);
        services.AddOptions<MailOptions>().Bind(section)
            .Validate(o => o.IsValid, $"La sección {MailOptions.SectionName} no es válida.").ValidateOnStart();
        if (!string.IsNullOrWhiteSpace(section[nameof(MailOptions.Host)]))
        {
            services.Replace(ServiceDescriptor.Singleton<IMailSender, SmtpMailSender>());
        }

        return services;
    }
}

/// <summary>Una conexión por correo: son pocos y así no hay una abierta que se caiga entre uno y otro.</summary>
internal sealed partial class SmtpMailSender(IOptions<MailOptions> options, ILogger<SmtpMailSender> logger) : IMailSender
{
    public async Task<Result> SendAsync(OutgoingMail mail, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mail);
        if (!MailboxAddress.TryParse(mail.To, out var to))
        {
            return Result.Failure(MailErrors.RecipientRejected);
        }

        var settings = options.Value;
        if (settings is not { Host: { } host, From: { } from })
        {
            return Result.Failure(MailErrors.NotConfigured);
        }

        using var message = Build(mail, to, MailboxAddress.Parse(from));
        using var client = new SmtpClient { Timeout = settings.TimeoutSeconds * 1000 };
        try
        {
            await client.ConnectAsync(host, settings.Port, ToSocketOptions(settings.Security), cancellationToken);
            if (!string.IsNullOrWhiteSpace(settings.User))
            {
                await client.AuthenticateAsync(settings.User, settings.Password ?? string.Empty, cancellationToken);
            }

            await client.SendAsync(message, cancellationToken);
        }
        catch (SmtpCommandException ex) when (ex.ErrorCode == SmtpErrorCode.RecipientNotAccepted && (int)ex.StatusCode >= 500)
        {
            return Result.Failure(MailErrors.RecipientRejected);
        }
        catch (Exception ex) when (IsServerFailure(ex))
        {
            // Sin el mensaje del servidor: suele repetir la dirección del destinatario.
            LogFailed(logger, mail.Id, ex.GetType().Name, (ex as SmtpCommandException)?.StatusCode.ToString());
            return Result.Failure(MailErrors.Unavailable);
        }

        await DisconnectAsync(client, cancellationToken);
        return Result.Success();
    }

    private static bool IsServerFailure(Exception ex) => ex is IOException or System.Net.Sockets.SocketException or TimeoutException
        or CommandException or ProtocolException or AuthenticationException or SslHandshakeException or NotSupportedException;

    private static MimeMessage Build(OutgoingMail mail, MailboxAddress to, MailboxAddress from)
    {
        from.Name = mail.FromName ?? from.Name;
        var body = new BodyBuilder { TextBody = mail.Body };
        foreach (var file in mail.Attachments)
        {
            body.Attachments.Add(file.FileName, file.Content.ToArray(), ContentType.Parse(file.ContentType));
        }

        var message = new MimeMessage { Subject = mail.Subject, Body = body.ToMessageBody(), MessageId = $"{mail.Id:N}@{from.Domain}" };
        message.From.Add(from);
        message.To.Add(to);
        return message;
    }

    private static SecureSocketOptions ToSocketOptions(MailSecurity security) => security switch
    {
        MailSecurity.Tls => SecureSocketOptions.SslOnConnect,
        MailSecurity.None => SecureSocketOptions.None,
        _ => SecureSocketOptions.StartTls,
    };

    /// <summary>El correo ya salió: fallar al despedirse no puede hacer que se envíe otra vez.</summary>
    private static async Task DisconnectAsync(SmtpClient client, CancellationToken cancellationToken)
    {
        try
        {
            await client.DisconnectAsync(quit: true, cancellationToken);
        }
        catch (Exception ex) when (IsServerFailure(ex) || ex is OperationCanceledException)
        {
            // La conexión se cierra igual al liberar el cliente.
        }
    }

    [LoggerMessage(EventId = 7101, Level = LogLevel.Warning, Message = "No se pudo enviar el correo {MailId}: {Failure} {Status}.")]
    private static partial void LogFailed(ILogger logger, Guid mailId, string failure, string? status);
}
