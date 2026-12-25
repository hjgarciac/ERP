# Módulo Currencies

Monedas de cada organización, tasas de cambio por fecha y conversión. Las decisiones y su porqué están en
[ADR-0015](../../../docs/adr/0015-monedas-y-tasas.md); aquí, cómo se usa.

## Convertir desde otro módulo

Se referencia `Erp.Modules.Currencies.Contracts` y se pide `ICurrencyConverter`:

```csharp
var conversion = await converter.ConvertAsync(
    new ConversionRequest(1500m, "USD", "COP", documentDate, documentTime, RateTypes.Official), cancellationToken);
if (conversion.IsFailure)
{
    return Result.Failure<decimal>(conversion.Error);             // p. ej. currencies.rate.not_available
}

var amount = conversion.Value.Amount;                             // redondeado con la política de la moneda de destino
var rateId = conversion.Value.Rate?.Id;                           // lo que guarda el documento
```

- La fecha y la hora son las del documento en la zona horaria de la sucursal. Rige la última tasa registrada hasta entonces,
  nunca una posterior. Si no es del mismo día, `Rate.IsStale` lo avisa y decide quien llama.
- `ExactAmount` es el importe sin redondear: para seguir calculando, no para mostrar.
- No se cruzan monedas: sin tasa directa ni inversa del par, falla.
- El documento guarda el **id** de la tasa. Corregirla crea otra, así que lo ya emitido no cambia.

Los decimales y el redondeo de una moneda se leen con `ICurrenciesApi`.

El módulo que emita documentos implementa `IExchangeRateUsage` para que el historial de una tasa diga cuáles la usaron.

## Añadir una fuente automática

Un paquete de país implementa `IExchangeRateProvider` y lo registra. Se traduce su `Code`
(`providers` en `web/src/shared/i18n/locales/*/currencies.json`) y cada organización lo elige en un tipo de tasa, en
`/admin/currencies`. Si la fuente tiene dirección o formato que puedan cambiar, van en la configuración del paquete
(`AddOptions`, sección `Localization:Packages:<código>`).

`Erp.Worker` consulta las fuentes cada `Currencies:RateFeed:IntervalMinutes` y pide también los últimos días, por si faltó
alguno. Una tasa manual, corregida o anulada nunca la reemplaza la fuente. En Development hay una fuente `simulated` con
valores inventados (`Currencies:SimulatedProvider`).

## Importar un CSV

Columnas `from,to,type,date,time,rate`, separadas por coma o punto y coma; hasta 5000 filas. Fecha `AAAA-MM-DD`, hora `HH:MM`
(vacía = desde el comienzo del día) y tasa sin separador de miles. Si una línea falla no se guarda ninguna, y repetir una tasa
ya registrada con el mismo valor no hace nada.

## Permisos

| Permiso | Para |
|---------|------|
| `currencies.settings.read` | Ver las monedas |
| `currencies.settings.manage` | Habilitar monedas y configurar los tipos de tasa |
| `currencies.rates.read` | Ver tasas y convertir |
| `currencies.rates.manage` | Registrar, importar, corregir y anular |

El plan básico admite una moneda; las tasas y las demás monedas necesitan la funcionalidad `multi_currency`.
