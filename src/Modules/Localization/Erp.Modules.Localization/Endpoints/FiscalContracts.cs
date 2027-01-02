using System.Net.Mime;
using Erp.Localization.Abstractions.Fiscal;
using Erp.Modules.Localization.Application;
using Erp.Modules.Localization.Domain;
using Erp.Modules.Localization.Infrastructure;
using FluentValidation;

namespace Erp.Modules.Localization.Endpoints;

/// <summary>Conexiones de una empresa y los proveedores que puede usar.</summary>
/// <param name="Providers">Vacío si el país de la empresa no tiene, o si no puede usar ninguno.</param>
public sealed record CompanyFiscalConnectionsResponse(
    IReadOnlyList<FiscalProviderResponse> Providers, IReadOnlyList<FiscalConnectionResponse> Connections);

/// <summary>Proveedor que puede elegir la empresa.</summary>
/// <param name="Name">En el idioma del usuario.</param>
/// <param name="Environments"><c>simulated</c>, <c>test</c> o <c>production</c>: solo los que la empresa puede usar.</param>
/// <param name="Contracts"><c>default</c> (del dueño del ERP) u <c>own</c> (de la empresa): solo los que sirven, el recomendado primero.</param>
public sealed record FiscalProviderResponse(
    string Code, string Name, IReadOnlyList<string> Environments, IReadOnlyList<string> Contracts, IReadOnlyList<FiscalProviderFieldResponse> Fields);

/// <summary>Dato que pide un proveedor.</summary>
/// <param name="Secret">Se envía entre las credenciales y nunca se devuelve.</param>
/// <param name="Options">Únicos valores admitidos; vacío = texto libre.</param>
public sealed record FiscalProviderFieldResponse(
    string Key, string Name, bool Required, bool Secret, IReadOnlyList<FiscalFieldOptionResponse> Options);

/// <summary>Un valor y su nombre en el idioma del usuario.</summary>
public sealed record FiscalFieldOptionResponse(string Value, string Name);

/// <summary>Conexión de una empresa con un proveedor. Nunca incluye las credenciales.</summary>
/// <param name="Contract"><c>default</c> (del dueño del ERP) u <c>own</c> (de la empresa).</param>
/// <param name="Status"><c>draft</c>, <c>active</c> o <c>closed</c>.</param>
/// <param name="HasSecrets">Si la empresa cargó credenciales.</param>
/// <param name="TestedAt">Última prueba con los datos actuales; <c>null</c> si falta.</param>
/// <param name="TestErrorCode">Por qué falló esa prueba.</param>
/// <param name="TestErrorText">Lo mismo en el idioma del usuario, si el error es del paquete de país.</param>
/// <param name="RowVersion">Se devuelve al guardar, para detectar cambios simultáneos.</param>
public sealed record FiscalConnectionResponse(
    Guid Id,
    string Provider,
    string ProviderName,
    string Environment,
    string Contract,
    string Status,
    IReadOnlyDictionary<string, string> Settings,
    bool HasSecrets,
    DateTimeOffset? TestedAt,
    string? TestErrorCode,
    string? TestErrorText,
    DateTimeOffset? ActivatedAt,
    DateTimeOffset? ClosedAt,
    uint RowVersion)
{
    internal static FiscalConnectionResponse From(ConnectionView view, FiscalTexts texts)
    {
        var c = view.Connection;
        return new FiscalConnectionResponse(
            c.Id, c.Provider, texts.Provider(c.Provider), FiscalNames.Of(c.Environment), c.Contract, c.Status,
            FiscalConnectionOpener.ReadSettings(c.Settings), c.ProtectedSecrets is not null, c.TestedAt, c.TestErrorCode, texts.Error(c.TestErrorCode),
            c.ActivatedAt, c.ClosedAt, view.RowVersion);
    }
}

/// <summary>Conexión nueva.</summary>
/// <param name="Settings">Parámetros por clave del proveedor.</param>
/// <param name="Secrets">Credenciales por clave; solo con el contrato propio.</param>
public sealed record CreateFiscalConnectionRequest(
    string? Provider,
    string? Environment,
    string? Contract,
    IReadOnlyDictionary<string, string>? Settings,
    IReadOnlyDictionary<string, string>? Secrets)
{
    internal NewFiscalConnection ToConnection() => new(
        Provider!, FiscalNames.ToEnvironment(Environment)!.Value, Contract!, Settings ?? FiscalNames.None, Secrets ?? FiscalNames.None);
}

/// <summary>Cambio de los datos de una conexión.</summary>
/// <param name="Settings">Todos los parámetros: los que falten se quitan.</param>
/// <param name="Secrets">Solo las credenciales que cambian; las demás se conservan.</param>
public sealed record UpdateFiscalConnectionRequest(
    IReadOnlyDictionary<string, string>? Settings, IReadOnlyDictionary<string, string>? Secrets, uint? RowVersion);

/// <summary>Última transmisión de un documento.</summary>
/// <param name="Id">Transmisión.</param>
/// <param name="DocumentId">Documento, en el módulo que lo guarda.</param>
/// <param name="Status">
/// <c>queued</c>, <c>sending</c>, <c>uncertain</c>, <c>pending</c>, <c>accepted</c>, <c>rejected</c>, <c>failed</c>, <c>blocked</c> o
/// <c>cancelled</c>.
/// </param>
/// <param name="Provider"><c>null</c> si aún no se ha enviado.</param>
/// <param name="Simulated">Sin validez fiscal: pasó por el simulador.</param>
/// <param name="ErrorCode">Por qué no avanza, si no lo dijo el proveedor.</param>
/// <param name="ErrorText">Lo mismo en el idioma del usuario, si el error es del paquete de país.</param>
/// <param name="CanResend">Si tiene sentido enviarlo otra vez o no esperar más.</param>
public sealed record FiscalDocumentResponse(
    Guid Id,
    Guid DocumentId,
    Guid CompanyId,
    Guid? BranchId,
    string DocumentType,
    string? Number,
    DateTimeOffset IssuedAt,
    string Status,
    bool InContingency,
    string? Provider,
    string? ProviderName,
    string? Environment,
    bool Simulated,
    IReadOnlyList<string> Messages,
    string? ErrorCode,
    string? ErrorText,
    bool CanResend)
{
    internal static FiscalDocumentResponse From(FiscalDocumentRow r, FiscalTexts texts) => new(
        r.Id, r.DocumentId, r.CompanyId, r.BranchId, r.DocumentType, r.Number, r.IssuedAt, r.Status, r.InContingency, r.Provider,
        r.Provider is null ? null : texts.Provider(r.Provider), r.Environment is { } environment ? FiscalNames.Of(environment) : null,
        r.Environment == FiscalEnvironment.Simulated, r.Messages?.Split('\n') ?? [], r.ErrorCode, texts.Error(r.ErrorCode),
        r.Status is not (FiscalSubmissionStates.Accepted or FiscalSubmissionStates.Cancelled or FiscalSubmissionStates.Sending));
}

/// <summary>Un documento con todo lo que se ha intentado.</summary>
/// <param name="Rounds">De la última a la primera; hay más de una si se reenvió un rechazado.</param>
/// <param name="Deliveries">Envíos al tercero, del último al primero; vacío si no se le ha enviado o no hay que hacerlo.</param>
/// <param name="CanDeliver">Si tiene sentido enviárselo al tercero ahora.</param>
/// <param name="HasPdf">Si ya hay un PDF para descargar.</param>
public sealed record FiscalDocumentDetailResponse(
    FiscalDocumentResponse Document,
    IReadOnlyList<FiscalRoundResponse> Rounds,
    IReadOnlyList<FiscalDeliveryResponse> Deliveries,
    bool CanDeliver,
    bool HasPdf);

/// <summary>Un envío de un documento aceptado al tercero.</summary>
/// <param name="Status">Uno de <c>queued</c>, <c>sent</c>, <c>no_recipient</c> o <c>failed</c>.</param>
/// <param name="Recipient">Dirección a la que se envió.</param>
/// <param name="NextAttemptAt">Cuándo se vuelve a intentar un envío que falló; <c>null</c> = no hay nada pendiente.</param>
/// <param name="ErrorCode">Por qué no ha salido.</param>
public sealed record FiscalDeliveryResponse(
    Guid Id, string Status, string? Recipient, DateTimeOffset RequestedAt, DateTimeOffset? SentAt, DateTimeOffset? NextAttemptAt, string? ErrorCode)
{
    internal static FiscalDeliveryResponse From(FiscalDelivery d) => new(
        d.Id, d.Status, d.Recipient, d.RequestedAt, d.SentAt, d.Status == FiscalDeliveryStates.Queued && d.ErrorCode is not null ? d.NextAttemptAt : null,
        d.Status == FiscalDeliveryStates.Sent ? null : d.ErrorCode);
}

/// <summary>Una ronda de transmisión.</summary>
/// <param name="Id">Identificador para descargar lo enviado.</param>
/// <param name="Attempts">Envíos hechos, sin contar las consultas.</param>
/// <param name="NextAttemptAt">Cuándo se vuelve a intentar; <c>null</c> = no hay nada pendiente.</param>
/// <param name="FailingSince">Desde cuándo no contesta el proveedor.</param>
/// <param name="ControlNumber">Segundo número, el que asigna el proveedor autorizado donde la norma lo usa.</param>
/// <param name="HasContent">Si hay contenido enviado para descargar.</param>
/// <param name="HasReceipt">Si el proveedor devolvió el archivo legal.</param>
public sealed record FiscalRoundResponse(
    Guid Id,
    int Round,
    string Status,
    string? ProviderName,
    string? Environment,
    int Attempts,
    DateTimeOffset? NextAttemptAt,
    DateTimeOffset? FailingSince,
    DateTimeOffset? SettledAt,
    string? TrackingId,
    string? UniqueCode,
    string? ControlNumber,
    IReadOnlyList<string> Messages,
    string? ErrorCode,
    string? ErrorText,
    bool HasContent,
    bool HasReceipt)
{
    internal static FiscalRoundResponse From(FiscalDocumentRow r, FiscalTexts texts) => new(
        r.Id, r.Round, r.Status, r.Provider is null ? null : texts.Provider(r.Provider),
        r.Environment is { } environment ? FiscalNames.Of(environment) : null, r.Attempts, r.NextAttemptAt, r.FailingSince, r.SettledAt,
        r.TrackingId, r.UniqueCode, r.ControlNumber, r.Messages?.Split('\n') ?? [], r.ErrorCode, texts.Error(r.ErrorCode), r.HasPayload, r.HasReceipt);
}

/// <summary>Nombres estables que viajan en la Api.</summary>
internal static class FiscalNames
{
    public static readonly IReadOnlyDictionary<string, string> None = new Dictionary<string, string>();

    private static readonly Dictionary<string, FiscalEnvironment> Environments =
        Enum.GetValues<FiscalEnvironment>().ToDictionary(Of, e => e, StringComparer.Ordinal);

    public static string Of(FiscalEnvironment environment) => environment switch
    {
        FiscalEnvironment.Simulated => "simulated",
        FiscalEnvironment.Test => "test",
        FiscalEnvironment.Production => "production",
        _ => throw new ArgumentOutOfRangeException(nameof(environment)),
    };

    public static FiscalEnvironment? ToEnvironment(string? name) =>
        name is not null && Environments.TryGetValue(name, out var environment) ? environment : null;
}

internal sealed class CreateFiscalConnectionRequestValidator : AbstractValidator<CreateFiscalConnectionRequest>
{
    public CreateFiscalConnectionRequestValidator()
    {
        RuleFor(r => r.Provider).NotEmpty().MaximumLength(40);
        RuleFor(r => r.Environment).NotEmpty().Must(e => string.IsNullOrEmpty(e) || FiscalNames.ToEnvironment(e) is not null);
        RuleFor(r => r.Contract).NotEmpty().MaximumLength(20);
    }
}

internal sealed class UpdateFiscalConnectionRequestValidator : AbstractValidator<UpdateFiscalConnectionRequest>
{
    public UpdateFiscalConnectionRequestValidator()
    {
        RuleFor(r => r.Settings).NotNull();
        RuleFor(r => r.RowVersion).NotNull();
    }
}
