namespace Erp.Localization.Abstractions.Fiscal;

/// <summary>
/// Con qué proveedor y con qué datos transmite una empresa (ADR-0030). Es lo que recibe el adaptador: ya trae las credenciales
/// descifradas, así que no se guarda, no se registra y no sale del proceso que transmite.
/// </summary>
/// <param name="Id">Conexión guardada; la transmisión queda atada a ella.</param>
/// <param name="Provider">Código de uno de <see cref="IFiscalDocumentAdapter.Providers"/>.</param>
/// <param name="Settings">Parámetros por clave (<see cref="FiscalProviderField.Key"/>).</param>
/// <param name="Secrets">Credenciales por clave.</param>
public sealed record FiscalConnection(
    Guid Id,
    Guid CompanyId,
    string Provider,
    FiscalEnvironment Environment,
    IReadOnlyDictionary<string, string> Settings,
    IReadOnlyDictionary<string, string> Secrets)
{
    /// <summary>Nunca los valores: una conexión puede terminar en un log por descuido.</summary>
    public override string ToString() => $"{nameof(FiscalConnection)} {Id} ({Provider}, {Environment})";
}

/// <summary>Dato que un proveedor pide para conectarse. Su nombre visible es <c>localization.fiscal.fields.&lt;clave&gt;</c>.</summary>
/// <param name="Secret">Se guarda cifrado y no se vuelve a mostrar.</param>
/// <param name="Options">Únicos valores admitidos; vacío = texto libre.</param>
public sealed record FiscalProviderField(string Key, bool Required, bool Secret, IReadOnlyList<string> Options)
{
    public static FiscalProviderField Text(string key, bool required = true) => new(key, required, Secret: false, []);

    public static FiscalProviderField Credential(string key) => new(key, Required: true, Secret: true, []);

    public static FiscalProviderField Choice(string key, bool required, params string[] options) => new(key, required, Secret: false, options);
}

/// <summary>Proveedor que un paquete sabe usar.</summary>
/// <param name="Code">Estable: queda guardado en las conexiones.</param>
/// <param name="Environments">Ambientes en los que funciona.</param>
public sealed record FiscalProvider(string Code, IReadOnlyList<FiscalEnvironment> Environments, IReadOnlyList<FiscalProviderField> Fields);

/// <summary>Con qué se busca un documento ya enviado. Sin seguimiento (se perdió la respuesta) se busca por sus demás datos.</summary>
public sealed record FiscalTracking(Guid DocumentId, string DocumentType, string? Number, string? UniqueCode, DateTimeOffset IssuedAt, string? TrackingId);
