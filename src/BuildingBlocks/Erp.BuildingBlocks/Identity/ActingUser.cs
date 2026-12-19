namespace Erp.BuildingBlocks.Identity;

/// <summary>
/// Usuario de los procesos sin petición HTTP (worker, pruebas): el de sistema, salvo que el trabajo se haga por encargo de un
/// usuario (una importación), y entonces el suyo, para que la auditoría y los permisos sean los de quien lo pidió. En la Api lo
/// reemplaza el usuario del token.
/// </summary>
public sealed class ActingUser : ICurrentUser
{
    private Guid? _userId;

    public Guid UserId => _userId ?? SystemUser.Id;

    /// <summary>Fija el usuario del alcance. Solo una vez: un alcance no cambia de usuario a medio trabajo.</summary>
    public void ActAs(Guid userId)
    {
        if (_userId is not null && _userId != userId)
        {
            throw new InvalidOperationException("El usuario del alcance ya está establecido y no se puede cambiar.");
        }

        _userId = userId;
    }
}
