namespace Erp.Modules.Currencies;

public static class CurrenciesPermissions
{
    /// <summary>Consultar las monedas habilitadas.</summary>
    public const string SettingsRead = "currencies.settings.read";

    /// <summary>Habilitar monedas y configurar los tipos de tasa.</summary>
    public const string SettingsManage = "currencies.settings.manage";

    /// <summary>Consultar tasas y convertir.</summary>
    public const string RatesRead = "currencies.rates.read";

    /// <summary>Registrar, importar, corregir y anular tasas.</summary>
    public const string RatesManage = "currencies.rates.manage";
}
