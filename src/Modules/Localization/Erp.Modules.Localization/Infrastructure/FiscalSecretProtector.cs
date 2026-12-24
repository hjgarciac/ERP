using System.Security.Cryptography;
using System.Text.Json;
using Erp.Modules.Localization.Application;
using Microsoft.AspNetCore.DataProtection;

namespace Erp.Modules.Localization.Infrastructure;

/// <summary>Cifra las credenciales fiscales con ASP.NET Core Data Protection, con un propósito que no comparte con nada más.</summary>
internal sealed class FiscalSecretProtector(IDataProtectionProvider provider) : IFiscalSecretProtector
{
    /// <summary>Propósito versionado: cambiarlo invalida todo lo cifrado antes.</summary>
    public const string Purpose = "Erp.Localization.FiscalConnection.Secrets.v1";

    private readonly IDataProtector _protector = provider.CreateProtector(Purpose);

    public string Protect(IReadOnlyDictionary<string, string> secrets) => _protector.Protect(JsonSerializer.Serialize(secrets));

    public IReadOnlyDictionary<string, string>? Unprotect(string protectedSecrets)
    {
        try
        {
            return JsonSerializer.Deserialize<Dictionary<string, string>>(_protector.Unprotect(protectedSecrets));
        }
        catch (CryptographicException)
        {
            return null;
        }
    }
}
