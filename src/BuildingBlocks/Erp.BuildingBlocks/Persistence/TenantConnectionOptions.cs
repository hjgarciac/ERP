namespace Erp.BuildingBlocks.Persistence;

/// <summary>Cómo se fija <c>app.tenant_id</c> en PostgreSQL según lo que haya entre la app y la base.</summary>
public enum TenantSessionMode
{
    /// <summary>
    /// Conexión directa o pool de Npgsql: <c>set_config(..., false)</c> al abrir cada conexión. Npgsql la limpia con
    /// <c>DISCARD ALL</c> al devolverla al pool (por eso se exige <c>No Reset On Close=false</c>).
    /// </summary>
    Session = 0,

    /// <summary>
    /// PgBouncer en <c>pool_mode=transaction</c>: el estado de sesión NO es fiable (otra petición puede recibir la misma
    /// conexión del servidor), así que nunca se usa. El tenant se fija con <c>set_config(..., true)</c> al empezar cada
    /// transacción y desaparece con ella; fuera de una transacción RLS no devuelve filas.
    /// </summary>
    TransactionPooler = 1,
}

/// <summary>Sección <c>Tenancy</c> de la configuración.</summary>
public sealed class TenantConnectionOptions
{
    public const string SectionName = "Tenancy";

    public TenantSessionMode SessionMode { get; set; } = TenantSessionMode.Session;

    /// <summary>
    /// Sentencias que cada conexión deja preparadas en modo <see cref="TenantSessionMode.Session"/>: interpretar una consulta y aplicarle las
    /// políticas RLS cuesta más que ejecutarla cuando va por clave (docs/performance). 0 lo desactiva. Con PgBouncer decide la cadena de
    /// conexión, porque depende de su versión.
    /// </summary>
    public int MaxAutoPrepare { get; set; } = 300;
}
