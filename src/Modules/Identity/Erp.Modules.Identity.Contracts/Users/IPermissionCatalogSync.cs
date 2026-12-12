namespace Erp.Modules.Identity.Contracts.Users;

/// <summary>Copia los permisos declarados en código a la tabla <c>identity.permission</c> de cada shard.</summary>
public interface IPermissionCatalogSync
{
    /// <summary>
    /// Idempotente. Un permiso que ya no se declara queda marcado como retirado, no se borra. Devuelve las claves de los
    /// shards en los que falló; uno que falla no impide los demás.
    /// </summary>
    Task<IReadOnlyList<string>> SynchronizeAsync(CancellationToken cancellationToken);
}
