using Erp.Localization.Abstractions.Fiscal;
using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;

namespace Erp.Modules.Localization.Domain;

public static class FiscalConnectionStates
{
    public const string Draft = "draft";
    public const string Active = "active";

    /// <summary>Ya no recibe documentos nuevos; los que se enviaron con ella se siguen consultando con ella.</summary>
    public const string Closed = "closed";
}

/// <summary>Quién contrató al proveedor (ADR-0030).</summary>
public static class FiscalContracts
{
    /// <summary>El dueño del ERP: las credenciales son configuración del despliegue y la empresa no las ve.</summary>
    public const string Default = "default";

    /// <summary>La empresa, que trae sus credenciales.</summary>
    public const string Own = "own";
}

/// <summary>
/// Proveedor con el que una empresa transmite sus documentos electrónicos (ADR-0030). Solo una activa por empresa. El proveedor y el
/// ambiente no cambian: para eso se abre otra y esta se cierra.
/// </summary>
public sealed class CompanyFiscalConnection : TenantOwnedEntity<Guid>
{
    private CompanyFiscalConnection(Guid id)
        : base(id)
    {
    }

    public Guid CompanyId { get; private set; }

    /// <summary>Paquete de país que aporta el proveedor.</summary>
    public string Package { get; private set; } = string.Empty;

    public string Provider { get; private set; } = string.Empty;

    public FiscalEnvironment Environment { get; private set; }

    /// <summary>Uno de <see cref="FiscalContracts"/>.</summary>
    public string Contract { get; private set; } = FiscalContracts.Default;

    /// <summary>Uno de <see cref="FiscalConnectionStates"/>.</summary>
    public string Status { get; private set; } = FiscalConnectionStates.Draft;

    /// <summary>Objeto JSON con los parámetros que no son secretos.</summary>
    public string Settings { get; private set; } = "{}";

    /// <summary>Credenciales propias, cifradas; <c>null</c> si no hay o son las del contrato predeterminado.</summary>
    public string? ProtectedSecrets { get; private set; }

    /// <summary>Última prueba hecha con los datos actuales.</summary>
    public DateTimeOffset? TestedAt { get; private set; }

    /// <summary>Por qué falló esa prueba; <c>null</c> si salió bien o no se ha hecho.</summary>
    public string? TestErrorCode { get; private set; }

    public DateTimeOffset? ActivatedAt { get; private set; }

    public DateTimeOffset? ClosedAt { get; private set; }

    public bool PassedTest => TestedAt is not null && TestErrorCode is null;

    public static CompanyFiscalConnection Create(
        Guid companyId, string package, string provider, FiscalEnvironment environment, string contract, string settings, string? protectedSecrets) =>
        new(Guid.CreateVersion7())
        {
            CompanyId = companyId,
            Package = package,
            Provider = provider,
            Environment = environment,
            Contract = contract,
            Settings = settings,
            ProtectedSecrets = protectedSecrets,
        };

    /// <summary>
    /// Cambia los datos, también de una activa (rotar una credencial no puede obligar a cerrarla). La prueba anterior deja de valer.
    /// </summary>
    public Result Configure(string settings, string? protectedSecrets)
    {
        if (Status == FiscalConnectionStates.Closed)
        {
            return Result.Failure(FiscalErrors.ConnectionClosed);
        }

        (Settings, ProtectedSecrets, TestedAt, TestErrorCode) = (settings, protectedSecrets, null, null);
        return Result.Success();
    }

    public void RecordTest(string? errorCode, DateTimeOffset now) => (TestedAt, TestErrorCode) = (now, errorCode);

    /// <summary>Quien llama cierra antes la que estuviera activa, en la misma transacción.</summary>
    public Result Activate(DateTimeOffset now)
    {
        if (Status == FiscalConnectionStates.Closed)
        {
            return Result.Failure(FiscalErrors.ConnectionClosed);
        }

        if (Status == FiscalConnectionStates.Active)
        {
            return Result.Success();
        }

        if (!PassedTest)
        {
            return Result.Failure(FiscalErrors.ConnectionNotTested);
        }

        (Status, ActivatedAt) = (FiscalConnectionStates.Active, now);
        return Result.Success();
    }

    public void Close(DateTimeOffset now)
    {
        if (Status != FiscalConnectionStates.Closed)
        {
            (Status, ClosedAt) = (FiscalConnectionStates.Closed, now);
        }
    }
}
