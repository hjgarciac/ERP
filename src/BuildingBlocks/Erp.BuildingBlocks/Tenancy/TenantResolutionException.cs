namespace Erp.BuildingBlocks.Tenancy;

/// <summary>No se pudo establecer el tenant de una operación. <see cref="Code"/> es estable (ProblemDetails, logs).</summary>
public sealed class TenantResolutionException : Exception
{
    public const string MissingCode = "tenant.missing";
    public const string NotFoundCode = "tenant.not_found";
    public const string InactiveCode = "tenant.inactive";

    public TenantResolutionException()
        : this(MissingCode, "No se pudo establecer el tenant.")
    {
    }

    public TenantResolutionException(string message)
        : this(MissingCode, message)
    {
    }

    public TenantResolutionException(string message, Exception innerException)
        : base(message, innerException)
    {
        Code = MissingCode;
    }

    public TenantResolutionException(string code, string message)
        : base(message)
    {
        Code = code;
    }

    public string Code { get; }

    public static string CodeFor(TenantResolutionStatus status) => status switch
    {
        TenantResolutionStatus.NotFound => NotFoundCode,
        TenantResolutionStatus.Inactive => InactiveCode,
        _ => MissingCode,
    };

    public static TenantResolutionException For(Guid tenantId, TenantResolutionStatus status) =>
        new(CodeFor(status), $"El tenant {tenantId} no se puede usar: {status}.");
}
