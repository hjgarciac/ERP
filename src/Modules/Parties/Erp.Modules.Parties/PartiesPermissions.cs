namespace Erp.Modules.Parties;

public static class PartiesPermissions
{
    public const string Read = "parties.parties.read";
    public const string Manage = "parties.parties.manage";

    /// <summary>Fijar el límite de crédito: quien vende no decide cuánto fiar.</summary>
    public const string CreditManage = "parties.credit.manage";

    public const string TaxAttributesManage = "parties.tax_attributes.manage";
}
