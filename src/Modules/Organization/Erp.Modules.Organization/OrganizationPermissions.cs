namespace Erp.Modules.Organization;

public static class OrganizationPermissions
{
    /// <summary>Consultar empresas, sucursales, almacenes y ubicaciones.</summary>
    public const string StructureRead = "organization.structure.read";

    public const string CompaniesManage = "organization.companies.manage";
    public const string BranchesManage = "organization.branches.manage";
    public const string WarehousesManage = "organization.warehouses.manage";
    public const string LocationsManage = "organization.locations.manage";
    public const string NumberingRead = "organization.numbering.read";
    public const string NumberingManage = "organization.numbering.manage";
}
