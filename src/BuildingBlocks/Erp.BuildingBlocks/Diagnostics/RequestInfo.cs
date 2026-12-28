using System.Diagnostics;
using System.Net;

namespace Erp.BuildingBlocks.Diagnostics;

/// <summary>
/// Origen de la operación en curso, para auditoría y diagnóstico. En HTTP lo llena el middleware de correlación; en un
/// handler de mensajes, el <c>correlation-id</c> del sobre, así un cambio hecho por el worker se enlaza con la petición
/// que lo originó.
/// </summary>
public interface IRequestInfo
{
    /// <summary>IP del cliente; <c>null</c> en trabajos en segundo plano.</summary>
    IPAddress? IpAddress { get; }

    string CorrelationId { get; }
}

/// <summary>Escritura de <see cref="IRequestInfo"/> al empezar el alcance: solo middleware de HTTP y de mensajes.</summary>
public interface IRequestInfoInitializer
{
    void Set(string? correlationId, IPAddress? ipAddress);
}

/// <summary>Implementación scoped de <see cref="IRequestInfo"/>.</summary>
public sealed class RequestInfo : IRequestInfo, IRequestInfoInitializer
{
    public const int CorrelationIdMaxLength = 64;

    private string? _correlationId;

    public IPAddress? IpAddress { get; private set; }

    /// <summary>
    /// Si nadie lo estableció, el de la operación que abrió este alcance (lo que un handler hace en otro alcance sigue siendo parte de la
    /// misma petición); si no hay, el de la traza actual o uno nuevo. Estable durante el alcance.
    /// </summary>
    public string CorrelationId => _correlationId ??= ErpTelemetry.Find(Activity.Current, ErpTelemetry.CorrelationId)
        ?? Activity.Current?.TraceId.ToHexString() ?? Guid.NewGuid().ToString("N");

    public void Set(string? correlationId, IPAddress? ipAddress)
    {
        IpAddress = ipAddress is { IsIPv4MappedToIPv6: true } ? ipAddress.MapToIPv4() : ipAddress;
        if (IsValidCorrelationId(correlationId))
        {
            _correlationId = correlationId;
        }
    }

    /// <summary>Llega de fuera y termina en logs y en la base: solo caracteres inocuos y longitud acotada.</summary>
    public static bool IsValidCorrelationId(string? value) =>
        value is { Length: > 0 and <= CorrelationIdMaxLength } &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');
}
