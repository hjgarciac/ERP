using Erp.SharedKernel.Results;

namespace Erp.BuildingBlocks.Authorization;

/// <summary>Motivos por los que se niega una operación. Sus códigos son contrato público.</summary>
public static class AccessErrors
{
    public static readonly Error PlanFeatureDisabled =
        new("auth.plan_feature_disabled", "El plan contratado no incluye esta funcionalidad.", ErrorType.Forbidden);

    public static readonly Error PermissionDenied =
        new("auth.permission_denied", "No tiene el permiso requerido.", ErrorType.Forbidden);

    public static readonly Error ScopeDenied =
        new("auth.scope_denied", "Su permiso no cubre esta empresa, sucursal o almacén.", ErrorType.Forbidden);

    public static readonly Error LimitExceeded =
        new("auth.limit_exceeded", "El valor supera el máximo que permite su rol.", ErrorType.Forbidden);

    public static readonly Error CreatorCannotApprove =
        new("auth.creator_cannot_approve", "Quien crea un documento no puede aprobarlo.", ErrorType.Forbidden);
}
