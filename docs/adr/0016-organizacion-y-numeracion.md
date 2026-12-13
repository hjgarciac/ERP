---
status: propuesto
date: 2026-12-13
---
# ADR-0016: Empresas, sucursales, almacenes y numeración

## Contexto
El alcance de los permisos, los parámetros y los documentos dependen de empresas, sucursales y almacenes reales. Además, los
documentos fiscales exigen consecutivos únicos y sin huecos, dentro de un rango y una vigencia autorizados, aunque muchas cajas
emitan a la vez.

## Decisión
- **Módulo `Organization`** (esquema `organization`): empresa → sucursal → almacén → ubicaciones en árbol. Una sucursal no cambia
  de empresa ni un almacén de sucursal: así la jerarquía que decide los permisos no cambia por debajo de los documentos.
- **Nada se borra, se desactiva**, de abajo arriba: una empresa con sucursales activas no se puede desactivar.
- **Lo fiscal de la empresa es genérico**: tipo, número y dígito de identificación, más `ext`. Su significado lo comprueba el
  paquete de país (`ILocalizationPackage`); la empresa guarda cuál usa y en qué versión. Sin paquete no se admite `ext`.
- **`IScopeResolver` usa la jerarquía real** en todos los módulos, con caché por tenant. Dar acceso a una sucursal lo da a sus
  almacenes; nunca al revés. Un id inexistente no da acceso.
- **El número se toma con un solo `UPDATE ... RETURNING`** en la conexión y la transacción del documento
  (`INumberingService.NextAsync`). La fila queda bloqueada hasta que termina: los documentos de una serie se emiten de uno en
  uno y revertir devuelve el número. Se descartó una secuencia de PostgreSQL porque deja huecos.
- **Elegir la serie va aparte** (`SelectAsync`), antes de abrir la transacción: conjunto de reglas `numbering` (ADR-0014), con
  tipo de documento, sucursal, punto de venta e identificación de la empresa. Sin regla aplicable se usa la única serie vigente;
  si hay varias es un error. Si la que indica la regla no sirve no se prueba otra: numerar con la equivocada no tiene arreglo.
- **La vigencia se juzga con la fecha de la sucursal**, calculada por PostgreSQL con su zona horaria.
- **Una serie usada solo cambia** el final del rango y de la vigencia, los avisos y el estado. Dos series de la misma empresa,
  tipo y prefijo no pueden compartir números.
- **El aviso diario** lo revisa el Worker cada hora, porque cada sucursal empieza su día a una hora. Cada serie avisa como mucho
  una vez por día (evento `NumberingSeriesAlerted`).
- **Los límites del plan** (empresas, sucursales, `multi_warehouse`) cuentan solo lo activo.

## Consecuencias
- Una transacción larga que ya tomó número frena a los demás documentos de la serie: hay que tomarlo lo más tarde posible.
- `identity.user_role` no tiene clave foránea hacia estas tablas: son de otro módulo (ADR-0001). La existencia se comprueba al
  asignar y, como nada se borra, no puede quedar huérfana.
- Los avisos se ven en la pantalla de numeración y en los logs. Enviarlos por correo queda para cuando haya notificaciones.
- Aún no hay paquetes de país ni módulos que emitan documentos; en Development hay dos tipos de documento de ejemplo.

## Confirmación
`tests/Erp.IntegrationTests/Organization`: 200 llamadas simultáneas dan 200 números consecutivos, revertir no consume, series
vencidas o agotadas, elección por reglas, aislamiento y permisos.
