using Microsoft.AspNetCore.DataProtection;

namespace Erp.Modules.Platform.Infrastructure;

/// <summary>Cifra las cadenas de conexión de los shards con ASP.NET Core Data Protection.</summary>
internal sealed class ConnectionStringProtector(IDataProtectionProvider provider)
{
    /// <summary>Propósito versionado: cambiarlo invalida todo lo cifrado antes.</summary>
    public const string Purpose = "Erp.Platform.TenantDatabase.ConnectionString.v1";

    private readonly IDataProtector _protector = provider.CreateProtector(Purpose);

    public string Protect(string connectionString) => _protector.Protect(connectionString);

    public string Unprotect(string protectedConnectionString) => _protector.Unprotect(protectedConnectionString);

    public string? ProtectOptional(string? connectionString) => connectionString is null ? null : Protect(connectionString);

    public string? UnprotectOptional(string? protectedConnectionString) =>
        protectedConnectionString is null ? null : Unprotect(protectedConnectionString);
}
