# Venezuela: qué debe validar el contador

Paquete `ve` 0.1.0, en vista previa: solo lo activan los tenants de prueba. **Ningún valor de esta lista está validado.** Los documentos se imprimen
con la leyenda «Documento de prueba, sin validez fiscal». Lo que falta construir está en el [plan](VE-plan.md).

Origen de cada valor:

* **Investigación**: sale de las fuentes del plan (firmas, prensa y blogs). Falta confirmarlo con la Gaceta Oficial.
* **Ejemplo**: no se encontró fuente. Se puso un valor para poder probar; **no tiene respaldo**.

Los datos están en `src/Localization/Erp.Localization.VE/Seeds/0.1.0/`. Todas las vigencias empiezan el 2026-01-01 porque desde ahí se cargaron, no
porque la norma empiece ese día: un documento con fecha anterior no calcula IVA.

## 1. IVA

| ✓ | Dato | Valor cargado | Origen | Archivo |
|---|------|---------------|--------|---------|
| ☐ | Alícuota general | 16 % | Investigación | `taxes.json`, `rules.json` |
| ☐ | Alícuota reducida | 8 % | Investigación | `taxes.json`, `rules.json` |
| ☐ | Adicional a bienes suntuarios | 15 %, sobre la misma base y además de la general | Investigación; la base es ejemplo | `taxes.json`, `rules.json` |
| ☐ | Exportación | 0 %, y se informa la base | Ejemplo | `taxes.json`, `rules.json` |
| ☐ | Exento y no sujeto | No llevan renglón de IVA | Ejemplo | `product-tax-categories.json` |
| ☐ | Contribuyente formal | No cobra IVA, ni en ventas ni como proveedor | Ejemplo | `rules.json` |
| ☐ | Nota de crédito o débito tras un cambio de alícuota | Usa la alícuota de la fecha de la nota | Ejemplo | `rules.json` |

## 2. Identificación

| ✓ | Dato | Valor cargado | Origen |
|---|------|---------------|--------|
| ☐ | Dígito del RIF | Módulo 11, pesos 3-2-7-6-5-4-3-2, letra por 4 (V=1, E=2, J=3, P=4, G=5); 10 y 11 dan 0 | Ejemplo: coincide con 8 RIF de instituciones conocidas |
| ☐ | Letra C del RIF | Se acepta con el dígito escrito y **no se comprueba** | Se desconoce su valor |
| ☐ | Cédula | V o E y de 1 a 8 dígitos | Ejemplo |
| ☐ | Pasaporte | Letras y números, sin longitud fija | Ejemplo |
| ☐ | Siglas `RIF`, `CI` y `PAS` | Código legal de cada tipo | Ejemplo |

## 3. Documentos e impresión

| ✓ | Dato | Valor cargado | Origen |
|---|------|---------------|--------|
| ☐ | Códigos de tipo | 01 factura, 02 nota de débito, 03 nota de crédito | Ejemplo |
| ☐ | Anulación | Se puede anular mientras no se transmita; hoy nada se transmite | Ejemplo |
| ☐ | Textos de la factura y las notas | Condición ante el IVA y clase de contribuyente | Ejemplo |

La factura **aún no imprime** la hora de emisión, el número de control, el domicilio fiscal ni los impuestos en bolívares cuando es en divisa. El núcleo
no entrega esos datos a las plantillas; se agregan en las fases 2 y 4.

## 4. Atributos que ya se guardan y ninguna regla usa

Clase de contribuyente, tipo de persona para ISLR, agente de retención, porcentaje de retención de IVA (75 o 100), actividad, municipio y los conceptos de
retención de los productos. Los usan las retenciones de la fase 3.
