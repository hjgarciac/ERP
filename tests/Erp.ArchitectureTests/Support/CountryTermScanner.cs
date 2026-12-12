using System.Text.RegularExpressions;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace Erp.ArchitectureTests.Support;

/// <summary>
/// Regla 3: busca términos de país, impuesto u organismo en identificadores (namespaces, tipos, miembros,
/// parámetros) y en literales de texto del IL. Compara palabras completas tras partir PascalCase/camelCase,
/// para que "Unit" no coincida con "nit".
/// </summary>
internal static partial class CountryTermScanner
{
    /// <summary>
    /// Términos que solo pueden aparecer en <c>src/Localization/*</c>. Ampliar al incorporar un país.
    /// </summary>
    public static readonly IReadOnlySet<string> ForbiddenTerms = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        // Países
        "colombia", "colombian", "venezuela", "venezuelan",
        // Organismos
        "dian", "seniat", "sat", "afip", "sunat",
        // Impuestos y unidades fiscales
        "iva", "vat", "uvt", "islr", "ica", "igtf", "retefuente", "reteiva", "reteica",
        // Identificaciones tributarias
        "nit", "rif", "rut", "ruc", "cufe",
    };

    public static IReadOnlyList<string> FindViolations(string assemblyPath, Func<TypeDefinition, bool>? typeFilter = null)
    {
        using var module = ModuleDefinition.ReadModule(assemblyPath);
        var violations = new List<string>();

        foreach (var type in module.GetTypes().Where(typeFilter ?? (_ => true)))
        {
            Check(violations, type.FullName, $"tipo {type.FullName}");
            foreach (var field in type.Fields)
            {
                Check(violations, field.Name, $"campo {type.FullName}.{field.Name}");
            }

            foreach (var property in type.Properties)
            {
                Check(violations, property.Name, $"propiedad {type.FullName}.{property.Name}");
            }

            foreach (var method in type.Methods)
            {
                Check(violations, method.Name, $"método {type.FullName}.{method.Name}");
                foreach (var parameter in method.Parameters)
                {
                    Check(violations, parameter.Name, $"parámetro {type.FullName}.{method.Name}({parameter.Name})");
                }

                if (!method.HasBody)
                {
                    continue;
                }

                foreach (var instruction in method.Body.Instructions.Where(i => i.OpCode == OpCodes.Ldstr))
                {
                    Check(violations, (string)instruction.Operand, $"literal en {type.FullName}.{method.Name}");
                }
            }
        }

        return violations;
    }

    public static IEnumerable<string> Words(string text) =>
        WordPattern().Matches(text).Select(m => m.Value);

    private static void Check(List<string> violations, string text, string location)
    {
        foreach (var word in Words(text).Where(ForbiddenTerms.Contains))
        {
            violations.Add($"'{word}' en {location}");
        }
    }

    // Mayúsculas seguidas (siglas) | palabra capitalizada o minúscula | letras no ASCII incluidas.
    [GeneratedRegex(@"\p{Lu}+(?!\p{Ll})|\p{Lu}?\p{Ll}+", RegexOptions.CultureInvariant)]
    private static partial Regex WordPattern();
}
