namespace Erp.BuildingBlocks.Identity;

/// <summary>
/// Usuario de sistema. Se usa mientras no exista autenticación (Keycloak) y para procesos internos.
/// </summary>
public sealed class SystemUser : ICurrentUser
{
    public static readonly Guid Id = new("00000000-0000-0000-0000-000000000001");

    public Guid UserId => Id;
}
