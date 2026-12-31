# src/Localization

Todo lo específico de un país vive aquí, nunca en el núcleo (ADR-0008, [ADR-0028](../../docs/adr/0028-mecanismo-de-paquetes-de-localizacion.md)).

| Carpeta | Qué es |
|---------|--------|
| [Erp.Localization.Abstractions](Erp.Localization.Abstractions) | Interfaces públicas, manifiesto y registro de paquetes. Es **núcleo**: no menciona ningún país |
| `Erp.Localization.<ISO>` | Un paquete por país: datos versionados y plugins |
| [_Template](_Template/README.md) | Plantilla y guía paso a paso para agregar un país |

Puntos de extensión. Lo que un paquete no registre usa la implementación genérica:

| Interfaz | Para qué | Genérica |
|----------|----------|----------|
| `IPartyIdValidator` | Tipos de identificación y su validación | Identificación sin validar del núcleo |
| `ITaxRuleProvider` | De qué conjunto de reglas salen los impuestos | El conjunto del paquete (`taxes.<código>`) |
| `IDocumentStatePolicy` | Estados fiscales y transiciones | Ninguno |
| `IAnnulmentPolicy` | Anular o corregir con nota crédito | Anular |
| `IPrintTemplateProvider` | Plantilla de impresión | La semilla del paquete o la neutral |
| `IFiscalDocumentAdapter` | Documentos electrónicos ante el organismo | No transmite |
| `IFiscalCalendar` | Vencimientos | Los de `fiscal-calendar.json` |
| `ILegalReport` | Libros y archivos legales. Los tabulares heredan de `SeededLegalReport` | Ninguno |
| `IExchangeRateProvider` | Fuente de tasas de cambio | Las del módulo de monedas |

Los tipos de identificación, los atributos y categorías fiscales y las fuentes de tasas de un paquete solo se ofrecen a los tenants con una empresa en su
país ([ADR-0038](../../docs/adr/0038-opciones-por-pais-del-tenant.md)). Lo decide `ITenantCountries`; quien muestre o valide opciones de paquetes debe usarlo.

Un paquete solo referencia `Erp.Localization.Abstractions`, `Erp.SharedKernel` y `Erp.BuildingBlocks`. Lo comprueban las pruebas de
arquitectura; su funcionamiento, `tests/Erp.LocalizationConformance`.
