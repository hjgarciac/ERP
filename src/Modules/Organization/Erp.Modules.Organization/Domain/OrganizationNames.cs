namespace Erp.Modules.Organization.Domain;

/// <summary>Nombres estables de los enumerados en la base, la API y los eventos.</summary>
internal static class OrganizationNames
{
    public static string Of(WarehouseType type) => type switch
    {
        WarehouseType.Transit => "transit",
        WarehouseType.Virtual => "virtual",
        _ => "normal",
    };

    public static WarehouseType? ToWarehouseType(string? name) => name switch
    {
        "normal" => WarehouseType.Normal,
        "transit" => WarehouseType.Transit,
        "virtual" => WarehouseType.Virtual,
        _ => null,
    };

    public static WarehouseType ReadWarehouseType(string name) => ToWarehouseType(name) ?? WarehouseType.Normal;

    public static string Of(SeriesAlert alert) => alert switch
    {
        SeriesAlert.Expired => "expired",
        SeriesAlert.Expiring => "expiring",
        SeriesAlert.Exhausted => "exhausted",
        _ => "running_out",
    };
}
