using System.Text.RegularExpressions;
using Erp.Documents.Calculation;
using Erp.Documents.Model;
using Erp.Localization.Abstractions.Companies;
using Erp.Localization.Abstractions.Documents;
using Erp.SharedKernel.Results;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.Documents.States;

/// <summary>Estados y acciones que todo tipo de documento trae; el paquete de país agrega los fiscales.</summary>
public static class DocumentStates
{
    /// <summary>Borrador: lo único que se edita. Se puede eliminar.</summary>
    public const string Draft = "draft";

    /// <summary>Emitido: numerado, calculado e inmutable.</summary>
    public const string Issued = "issued";

    /// <summary>Anulado: sigue existiendo (y su número también), pero no cuenta.</summary>
    public const string Voided = "voided";

    /// <summary>Estado fiscal inicial de todo documento: el núcleo no sabe de organismos fiscales.</summary>
    public const string FiscalNone = FiscalStateModel.Initial;

    /// <summary>Acción que emite el documento.</summary>
    public const string Issue = "issue";

    /// <summary>Acción que anula un documento emitido.</summary>
    public const string Void = "void";
}

/// <summary>Las dos máquinas de estados de un documento.</summary>
public enum DocumentTrack
{
    /// <summary>Ciclo de vida: borrador → emitido → anulado.</summary>
    Lifecycle = 1,

    /// <summary>Estado ante el organismo fiscal; lo define el paquete de país (pendiente, transmitido, validado...).</summary>
    Fiscal = 2,
}

/// <summary>Un estado posible.</summary>
/// <param name="Code">Código estable (minúsculas); se guarda en el documento.</param>
/// <param name="IsVoided">El documento deja de contar (no suma en pendientes ni en saldos).</param>
public sealed record DocumentState(string Code, bool IsVoided = false);

/// <summary>Cambio de estado permitido, con sus guardas.</summary>
/// <param name="Code">Acción (p. ej. <c>issue</c>, <c>void</c>, <c>transmit</c>).</param>
/// <param name="From">Estados desde los que se puede hacer.</param>
/// <param name="To">Estado al que lleva.</param>
public sealed record DocumentTransition(string Code, IReadOnlyList<string> From, string To)
{
    /// <summary>Exige un motivo, que se guarda en el documento y viaja en el evento.</summary>
    public bool RequiresReason { get; init; }

    /// <summary>Condiciones sin E/S que deben cumplirse (las que leen otros módulos van en <see cref="IDocumentTransitionGuard"/>).</summary>
    public IReadOnlyList<Func<Document, Result>> Guards { get; init; } = [];
}

/// <summary>Máquina de estados de una de las pistas de un tipo de documento. Inmutable.</summary>
public sealed class DocumentStateMachine
{
    private readonly Dictionary<string, DocumentState> _states;

    internal DocumentStateMachine(string initial, IEnumerable<DocumentState> states, IEnumerable<DocumentTransition> transitions)
    {
        _states = states.ToDictionary(s => s.Code, StringComparer.Ordinal);
        Initial = initial;
        Transitions = [.. transitions];
    }

    public string Initial { get; }

    public IReadOnlyCollection<DocumentState> States => _states.Values;

    public IReadOnlyList<DocumentTransition> Transitions { get; }

    public DocumentState? FindState(string code) => _states.GetValueOrDefault(code);

    /// <summary>La transición con ese código que sale de <paramref name="from"/>, o <c>null</c> si no la hay.</summary>
    public DocumentTransition? Find(string transition, string from) =>
        Transitions.FirstOrDefault(t => t.Code == transition && t.From.Contains(from, StringComparer.Ordinal));

    /// <summary>Si esa transición termina en ese estado: es decir, si ya pudo haberse aplicado.</summary>
    public bool LeadsTo(string transition, string state) => Transitions.Any(t => t.Code == transition && t.To == state);
}

/// <summary>Tipo de documento ya armado: el del módulo más los estados fiscales del paquete de la empresa.</summary>
public sealed class DocumentTypeDefinition
{
    internal DocumentTypeDefinition(DocumentTypeBuilder builder)
    {
        Code = builder.Code;
        Lifecycle = builder.BuildTrack(DocumentTrack.Lifecycle);
        Fiscal = builder.BuildTrack(DocumentTrack.Fiscal);
        RequiresParty = builder.PartyRequired;
        RoundingScope = builder.Rounding;
        RateType = builder.DefaultRateType;
        IsNumbered = builder.Numbered;
        FiscalTransitionOnIssue = builder.FiscalOnIssue;
        TaxRulesFromLinkKind = builder.TaxRulesSource;
        HasFixedAmounts = builder.FixedAmounts;
    }

    /// <summary><c>modulo.tipo</c>; el mismo con que se numera (P13).</summary>
    public string Code { get; }

    public DocumentStateMachine Lifecycle { get; }

    public DocumentStateMachine Fiscal { get; }

    public bool RequiresParty { get; }

    /// <summary>Redondeo por línea o por documento, si la moneda no dice otra cosa.</summary>
    public RoundingScope RoundingScope { get; }

    /// <summary>Tipo de tasa con que se fija la tasa al emitir.</summary>
    public string RateType { get; }

    /// <summary>Toma consecutivo al emitir.</summary>
    public bool IsNumbered { get; }

    /// <summary>Transición fiscal que se aplica sola al emitir (p. ej. pasar a «pendiente de transmitir»).</summary>
    public string? FiscalTransitionOnIssue { get; }

    /// <summary>
    /// Clase de vínculo cuyos orígenes fijan la versión de las reglas de impuestos (p. ej. una nota crédito con la de su factura);
    /// <c>null</c> = la vigente en la fecha del documento.
    /// </summary>
    public string? TaxRulesFromLinkKind { get; }

    /// <summary>Sus importes ya vienen calculados de otros documentos: ni impuestos ni redondeo de caja.</summary>
    public bool HasFixedAmounts { get; }

    public DocumentStateMachine Track(DocumentTrack track) => track == DocumentTrack.Fiscal ? Fiscal : Lifecycle;
}

/// <summary>Arma un tipo de documento: primero el módulo dueño, después los estados fiscales del paquete de país.</summary>
public sealed partial class DocumentTypeBuilder
{
    private readonly Dictionary<DocumentTrack, List<DocumentState>> _states = new()
    {
        [DocumentTrack.Lifecycle] =
        [
            new DocumentState(DocumentStates.Draft),
            new DocumentState(DocumentStates.Issued),
            new DocumentState(DocumentStates.Voided, IsVoided: true),
        ],
        [DocumentTrack.Fiscal] = [new DocumentState(DocumentStates.FiscalNone)],
    };

    private readonly Dictionary<DocumentTrack, List<DocumentTransition>> _transitions = new()
    {
        [DocumentTrack.Lifecycle] =
        [
            new DocumentTransition(DocumentStates.Issue, [DocumentStates.Draft], DocumentStates.Issued),
            new DocumentTransition(DocumentStates.Void, [DocumentStates.Issued], DocumentStates.Voided) { RequiresReason = true },
        ],
        [DocumentTrack.Fiscal] = [],
    };

    public DocumentTypeBuilder(string code)
    {
        if (code is not { Length: <= 60 } || !CodePattern().IsMatch(code))
        {
            throw new ArgumentException($"Tipo de documento '{code}' inválido: debe ser modulo.tipo en minúsculas.", nameof(code));
        }

        Code = code;
    }

    public string Code { get; }

    internal bool PartyRequired { get; private set; }

    internal RoundingScope Rounding { get; private set; } = RoundingScope.PerLine;

    internal string DefaultRateType { get; private set; } = "official";

    internal bool Numbered { get; private set; } = true;

    internal string? FiscalOnIssue { get; private set; }

    internal string? TaxRulesSource { get; private set; }

    internal bool FixedAmounts { get; private set; }

    public DocumentTypeBuilder RequireParty()
    {
        PartyRequired = true;
        return this;
    }

    public DocumentTypeBuilder RoundBy(RoundingScope scope)
    {
        Rounding = scope;
        return this;
    }

    public DocumentTypeBuilder FixRateWith(string rateType)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rateType);
        DefaultRateType = rateType;
        return this;
    }

    /// <summary>
    /// Documento que certifica importes de otros ya emitidos: no se le calculan impuestos, aunque haya reglas, ni se redondea a la moneda en
    /// efectivo.
    /// </summary>
    public DocumentTypeBuilder WithFixedAmounts()
    {
        FixedAmounts = true;
        return this;
    }

    /// <summary>Documentos internos que no llevan consecutivo.</summary>
    public DocumentTypeBuilder WithoutNumbering()
    {
        Numbered = false;
        return this;
    }

    public DocumentTypeBuilder AddState(DocumentTrack track, string code, bool isVoided = false)
    {
        EnsureCode(code);
        if (_states[track].Any(s => s.Code == code))
        {
            throw new InvalidOperationException($"{Code}: el estado '{code}' ya existe.");
        }

        _states[track].Add(new DocumentState(code, isVoided));
        return this;
    }

    public DocumentTypeBuilder AddTransition(DocumentTrack track, DocumentTransition transition)
    {
        ArgumentNullException.ThrowIfNull(transition);
        EnsureCode(transition.Code);
        _transitions[track].RemoveAll(t => t.Code == transition.Code && t.From.Intersect(transition.From).Any());
        _transitions[track].Add(transition);
        return this;
    }

    /// <summary>Cambia una transición existente (p. ej. para agregarle guardas o restringir desde dónde se puede).</summary>
    public DocumentTypeBuilder ChangeTransition(DocumentTrack track, string code, Func<DocumentTransition, DocumentTransition> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        var list = _transitions[track];
        var found = list.FindIndex(t => t.Code == code);
        if (found < 0)
        {
            throw new InvalidOperationException($"{Code}: no hay transición '{code}' que cambiar.");
        }

        list[found] = change(list[found]);
        return this;
    }

    /// <summary>
    /// El documento se calcula con la misma versión de reglas de impuestos de los documentos de los que viene por vínculos de esa
    /// clase, no con la vigente: así una devolución prorratea con las reglas de la venta original. Todos sus orígenes deben
    /// tener la misma versión; si el origen no tenía reglas, el documento tampoco lleva impuestos. También usa la fecha de los
    /// orígenes y sus importes para las bases mínimas de retención.
    /// </summary>
    public DocumentTypeBuilder TaxRulesFromSource(string linkKind)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(linkKind);
        TaxRulesSource = linkKind;
        return this;
    }

    /// <summary>Transición fiscal que se aplica en la misma transacción de la emisión.</summary>
    public DocumentTypeBuilder OnIssueFiscal(string transition)
    {
        EnsureCode(transition);
        FiscalOnIssue = transition;
        return this;
    }

    /// <summary>Agrega los estados fiscales de un paquete. Solo esa pista: el ciclo de vida es del núcleo.</summary>
    internal DocumentTypeBuilder UseFiscalStates(FiscalStateModel model)
    {
        foreach (var state in model.States)
        {
            AddState(DocumentTrack.Fiscal, state);
        }

        foreach (var transition in model.Transitions)
        {
            AddTransition(
                DocumentTrack.Fiscal,
                new DocumentTransition(transition.Code, transition.From, transition.To) { RequiresReason = transition.RequiresReason });
        }

        return model.OnIssue is { } onIssue ? OnIssueFiscal(onIssue) : this;
    }

    public DocumentTypeDefinition Build()
    {
        foreach (var track in new[] { DocumentTrack.Lifecycle, DocumentTrack.Fiscal })
        {
            var states = _states[track].Select(s => s.Code).ToHashSet(StringComparer.Ordinal);
            foreach (var transition in _transitions[track])
            {
                if (!states.Contains(transition.To) || transition.From.Count == 0 || transition.From.Any(f => !states.Contains(f)))
                {
                    throw new InvalidOperationException($"{Code}: la transición '{transition.Code}' usa un estado que no existe.");
                }

                if (track == DocumentTrack.Lifecycle && transition.To == DocumentStates.Draft)
                {
                    throw new InvalidOperationException($"{Code}: ningún documento vuelve a borrador; se corrige con otro documento.");
                }
            }
        }

        var issue = _transitions[DocumentTrack.Lifecycle].Where(t => t.Code == DocumentStates.Issue).ToList();
        if (issue is not [{ From: [DocumentStates.Draft] }])
        {
            throw new InvalidOperationException($"{Code}: la emisión debe ir desde el borrador, una sola vez.");
        }

        if (FiscalOnIssue is { } fiscal && _transitions[DocumentTrack.Fiscal].All(t => t.Code != fiscal))
        {
            throw new InvalidOperationException($"{Code}: la transición fiscal '{fiscal}' no existe.");
        }

        return new DocumentTypeDefinition(this);
    }

    internal DocumentStateMachine BuildTrack(DocumentTrack track) =>
        new(track == DocumentTrack.Fiscal ? DocumentStates.FiscalNone : DocumentStates.Draft, _states[track], _transitions[track]);

    private void EnsureCode(string code)
    {
        if (code is not { Length: <= 30 } || !StateCodePattern().IsMatch(code))
        {
            throw new ArgumentException($"{Code}: código '{code}' inválido (a-z, 0-9 y _, máximo 30).", nameof(code));
        }
    }

    [GeneratedRegex(@"^[a-z][a-z0-9_]*\.[a-z][a-z0-9_]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex CodePattern();

    [GeneratedRegex(@"^[a-z][a-z0-9_]*\z", RegexOptions.CultureInvariant)]
    private static partial Regex StateCodePattern();
}

/// <summary>Condición que lee datos (de otros módulos, por sus Contracts) antes de una transición. Se consulta ANTES de la transacción.</summary>
public interface IDocumentTransitionGuard
{
    Task<Result> CheckAsync(DocumentTransitionRequest request, CancellationToken cancellationToken);
}

/// <summary>
/// Transición que se quiere hacer. En la pista fiscal, que mueve el worker, el documento llega sin líneas ni impuestos; quien los
/// necesite ahí, que los lea.
/// </summary>
public sealed record DocumentTransitionRequest(
    Document Document, DocumentTypeDefinition Type, DocumentTrack Track, DocumentTransition Transition, string? Reason);

internal sealed record DocumentTypeRegistration(string Code, Action<DocumentTypeBuilder> Configure);

/// <summary>
/// Tipos de documento registrados. Cada paquete de país instalado tiene su propia versión de cada tipo, con sus estados
/// fiscales: cuál rige depende de la empresa del documento.
/// </summary>
public sealed class DocumentTypeRegistry
{
    private readonly Dictionary<string, DocumentTypeDefinition> _types;
    private readonly Dictionary<string, Dictionary<string, DocumentTypeDefinition>> _byPackage;

    /// <param name="registrations">Tipos que declararon los módulos.</param>
    /// <param name="generic">Estados fiscales de las empresas sin paquete.</param>
    /// <param name="packages">Los de cada paquete instalado.</param>
    internal DocumentTypeRegistry(
        IEnumerable<DocumentTypeRegistration> registrations, IDocumentStatePolicy generic, IReadOnlyDictionary<string, IDocumentStatePolicy> packages)
    {
        var all = registrations.ToList();
        _types = Build(all, generic);
        _byPackage = packages.ToDictionary(p => p.Key, p => Build(all, p.Value), StringComparer.Ordinal);
    }

    public IReadOnlyCollection<DocumentTypeDefinition> All => _types.Values;

    /// <summary>El tipo como lo ve una empresa con ese paquete.</summary>
    /// <param name="code"><c>modulo.tipo</c>.</param>
    /// <param name="package">Paquete activo de la empresa; <c>null</c> = ninguno, o no importan los estados fiscales.</param>
    public Result<DocumentTypeDefinition> Find(string code, string? package = null)
    {
        var types = _types;
        if (package is not null && !_byPackage.TryGetValue(package, out types))
        {
            return Result.Failure<DocumentTypeDefinition>(LocalizationErrors.PackageNotInstalled.With("package", package));
        }

        return types.TryGetValue(code, out var type)
            ? Result.Success(type)
            : Result.Failure<DocumentTypeDefinition>(DocumentErrors.TypeUnknown.With("type", code));
    }

    private static Dictionary<string, DocumentTypeDefinition> Build(List<DocumentTypeRegistration> registrations, IDocumentStatePolicy policy)
    {
        var types = new Dictionary<string, DocumentTypeDefinition>(StringComparer.Ordinal);
        foreach (var registration in registrations)
        {
            var builder = new DocumentTypeBuilder(registration.Code);
            registration.Configure(builder);
            if (policy.For(registration.Code) is { } fiscal)
            {
                builder.UseFiscalStates(fiscal);
            }

            if (!types.TryAdd(registration.Code, builder.Build()))
            {
                throw new InvalidOperationException($"El tipo de documento '{registration.Code}' está registrado dos veces.");
            }
        }

        return types;
    }
}

public static class DocumentTypeServiceCollectionExtensions
{
    /// <summary>Declara un tipo de documento del módulo; su código debe empezar por <c>{moduleName}.</c>.</summary>
    public static IServiceCollection AddDocumentType(
        this IServiceCollection services, string moduleName, string code, Action<DocumentTypeBuilder>? configure = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(moduleName);
        if (!code.StartsWith(moduleName + ".", StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"El módulo '{moduleName}' no puede declarar el tipo de documento '{code}' de otro módulo.");
        }

        services.AddSingleton(new DocumentTypeRegistration(code, configure ?? (_ => { })));
        return services;
    }
}
