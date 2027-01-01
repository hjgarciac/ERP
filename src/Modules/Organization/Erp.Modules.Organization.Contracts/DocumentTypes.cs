using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Modules.Organization.Contracts;

/// <summary>Tipo de documento que necesita consecutivo. Su nombre visible lo traduce la pantalla a partir del código.</summary>
public sealed partial record DocumentTypeDefinition
{
    public const int CodeMaxLength = 60;

    /// <summary>Declara el tipo; su código no cambia nunca.</summary>
    /// <param name="code"><c>modulo.tipo</c>; estable: lo guardan las series.</param>
    public DocumentTypeDefinition(string code)
    {
        if (code is not { Length: <= CodeMaxLength } || !CodePattern().IsMatch(code))
        {
            throw new ArgumentException($"Tipo de documento '{code}' inválido: debe ser modulo.tipo en minúsculas.", nameof(code));
        }

        Code = code;
    }

    public string Code { get; }

    /// <summary>Solo se ofrece para numerar si alguna empresa del tenant documenta sus retenciones con comprobante.</summary>
    public bool OnlyWithCertificates { get; init; }

    [GeneratedRegex(@"^[a-z][a-z0-9_]*\.[a-z][a-z0-9_]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex CodePattern();
}

public static class DocumentTypeServiceCollectionExtensions
{
    /// <summary>Declara los documentos que numera un módulo; todos los códigos deben empezar por <c>{moduleName}.</c>.</summary>
    public static IServiceCollection AddDocumentTypes(
        this IServiceCollection services, string moduleName, params DocumentTypeDefinition[] definitions)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleName);
        ArgumentNullException.ThrowIfNull(definitions);
        foreach (var definition in definitions)
        {
            if (!definition.Code.StartsWith(moduleName + ".", StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"El módulo '{moduleName}' no puede declarar el tipo de documento '{definition.Code}' de otro módulo.");
            }

            services.AddSingleton(definition);
        }

        return services;
    }
}
