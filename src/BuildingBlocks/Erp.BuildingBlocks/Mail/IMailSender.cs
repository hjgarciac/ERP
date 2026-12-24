using Erp.SharedKernel.Results;

namespace Erp.BuildingBlocks.Mail;

/// <summary>Archivo que va con un correo.</summary>
/// <param name="ContentType">Tipo de medio.</param>
public sealed record MailAttachment(string FileName, string ContentType, ReadOnlyMemory<byte> Content);

/// <summary>Correo para una persona. El remitente es el del despliegue; aquí solo se elige el nombre que se muestra.</summary>
/// <param name="Id">Estable entre reintentos: si uno llega dos veces, el lector de correo puede reconocerlo.</param>
/// <param name="FromName">Nombre visible de quien envía.</param>
/// <param name="To">Una sola dirección.</param>
/// <param name="Body">Texto sin formato.</param>
public sealed record OutgoingMail(
    Guid Id, string? FromName, string To, string Subject, string Body, IReadOnlyList<MailAttachment> Attachments);

/// <summary>Envía correo. Solo lo llama un worker, nunca la transacción de negocio (ADR-0005).</summary>
public interface IMailSender
{
    /// <summary>Entrega un correo al servidor. Que lo reciba no quiere decir que llegue al buzón.</summary>
    /// <returns>Uno de <see cref="MailErrors"/> si no salió. No lanza por fallas del servidor de correo.</returns>
    Task<Result> SendAsync(OutgoingMail mail, CancellationToken cancellationToken);
}

public static class MailErrors
{
    /// <summary>Reintentar puede servir.</summary>
    public static readonly Error Unavailable = new("mail.unavailable", "El servidor de correo no está disponible.");

    /// <summary>Reintentar no sirve hasta corregir la dirección.</summary>
    public static readonly Error RecipientRejected = new("mail.recipient_rejected", "La dirección de correo no es válida o no existe.");

    public static readonly Error NotConfigured = new("mail.not_configured", "El envío de correo no está configurado.");
}

/// <summary>Donde nadie configuró un servidor de correo.</summary>
public sealed class NoMailSender : IMailSender
{
    public Task<Result> SendAsync(OutgoingMail mail, CancellationToken cancellationToken) =>
        Task.FromResult(Result.Failure(MailErrors.NotConfigured));
}
