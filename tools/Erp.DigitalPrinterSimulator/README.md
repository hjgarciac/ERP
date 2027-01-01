# Imprenta digital simulada

Programa que hace de imprenta digital autorizada de Venezuela, para probar y mostrar la factura digital sin contratar una. **Nada de lo que asigna tiene
validez fiscal**, y solo lo pueden usar las empresas de un tenant de prueba. Por qué existe: [ADR-0042](../../docs/adr/0042-numero-de-control-del-proveedor-autorizado.md).

El formato es inventado. Su comportamiento imita lo que documenta una imprenta real.

## Usarlo

Con la Api, el Worker y la web [levantados](../../docs/servicios-locales.md):

```powershell
dotnet run --project tools/Erp.DigitalPrinterSimulator
```

1. Abra http://127.0.0.1:5190.
2. En la empresa con el paquete de Venezuela, cree una conexión con **Imprenta simulada en un programa aparte** y la clave `imprenta-de-prueba`.
3. Pruébela y actívela.
4. Emita una factura. Aparece en la página y, unos segundos después, recibe su número de control.

## Qué hace

| Situación | Respuesta | En el ERP |
|-----------|-----------|-----------|
| Todo bien | Lo recibe y a los 15 segundos asigna un número de control consecutivo por empresa | Con número de control, se entrega al cliente |
| Falta un número anterior de la serie | `409` | En cola: se reintenta solo |
| Los totales no cuadran, falta un dato o la nota no corresponde a su factura | `422` con los motivos | Rechazado; no gasta número |
| La clave no es válida | `401` | Error de la conexión |
| «No está disponible» | `503` | En cola; si dura, contingencia |
| «Recibe, pero la respuesta se pierde» | Corta la comunicación | Consulta antes de reenviar |

Las dos últimas se eligen en la página, igual que la demora.

**Cada serie empieza en 1.** Si la suya empieza en otro número, o si anuló una factura que no llegó a salir, escriba en la página el número que sigue. Si no,
las siguientes se quedan esperando.

## Opciones

| Opción | Por defecto |
|--------|-------------|
| `--urls` | `http://127.0.0.1:5190`. Si la cambia, cambie también `Localization:Packages:ve:PrinterSimulator:Url` en la Api y el Worker |
| `--Simulator:Key` | `imprenta-de-prueba` |
| `--Simulator:File` | `imprenta-simulada.json`, junto al programa compilado. Vacío = lo olvida todo al cerrar |

La página no pide clave: no lo publique fuera de su equipo.
