using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Platform.Domain.Flags;

/// <summary>Porcentaje de tenants para los que está encendido un flag declarado en código. Sin fila, 0 %.</summary>
public sealed class FlagRollout
{
    public FlagRollout(string flag) => Flag = flag;

    public string Flag { get; private set; }

    public int Percentage { get; private set; }

    public Result SetPercentage(int percentage)
    {
        if (percentage is < 0 or > 100)
        {
            return Result.Failure(FlagErrors.PercentageInvalid);
        }

        Percentage = percentage;
        return Result.Success();
    }

    /// <summary>
    /// Posición fija del tenant (0–99) para un flag: al subir el porcentaje los que ya lo tenían lo conservan, y cada flag
    /// empieza por tenants distintos.
    /// </summary>
    public static int BucketOf(string flag, Guid tenantId)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{flag}:{tenantId:N}"));
        return (int)(BinaryPrimitives.ReadUInt32BigEndian(hash) % 100);
    }

    /// <summary>La decisión para un tenant manda; si no la hay, el porcentaje.</summary>
    public static bool IsEnabled(string flag, Guid tenantId, int percentage, bool? tenantDecision) =>
        tenantDecision ?? BucketOf(flag, tenantId) < percentage;
}

/// <summary>Decisión para un tenant concreto, por encima del porcentaje.</summary>
public sealed class TenantFeatureFlag : ITenantOwned
{
    public TenantFeatureFlag(string flag, bool enabled)
    {
        Flag = flag;
        Enabled = enabled;
    }

    public Guid TenantId { get; private set; }

    public string Flag { get; private set; }

    public bool Enabled { get; private set; }

    public void Set(bool enabled) => Enabled = enabled;
}

/// <summary>Errores de los flags. Sus códigos son contrato público.</summary>
public static class FlagErrors
{
    public const int FlagMaxLength = 120;

    public static readonly Error NotFound = Error.NotFound("platform.flag.not_found", "El flag no existe.");

    public static readonly Error PercentageInvalid =
        Error.Validation("platform.flag.percentage_invalid", "El porcentaje debe estar entre 0 y 100.");
}
