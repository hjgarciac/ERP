---
status: propuesto
date: 2026-12-13
---
# ADR-0017: Maestro único de terceros

## Contexto
La misma persona puede ser cliente, proveedor y empleado a la vez. Su identificación, sus atributos fiscales y sus municipios
dependen del país, y lo fiscal cambia con el tiempo: un documento debe poder explicarse con lo que regía en su fecha.

## Decisión
- **Un solo registro por tercero** (módulo `Parties`, esquema `parties`) y sus roles en `party_role`, con las condiciones propias de
  cada uno: plazo de pago (cliente y proveedor); lista de precios, crédito y vendedor (cliente). El vendedor es otro tercero con
  el rol `salesperson`. Nada se borra: terceros, roles, contactos y direcciones se desactivan.
- **Dónde es única la identificación** lo decide el parámetro `parties.identification.uniqueness`: en todo el tenant (por defecto,
  los terceros son comunes a todas las empresas) o por empresa (cada una lleva los suyos). Un tercero no cambia de empresa, y
  cambiar el parámetro no toca los que existen. Uno por empresa nunca repite a uno común.
- **La identificación la valida el país**: cada paquete registra un `IPartyIdValidator` con sus tipos y devuelve la forma canónica,
  que es la que se guarda y se compara. El módulo trae uno genérico que solo quita separadores y no juzga el dígito.
- **Los atributos fiscales los define el paquete** (`AddPartyTaxAttributes`). Cada valor tiene vigencia; ni él ni su inicio cambian.
  Registrar otro cierra el que no tenía fin el día antes, cualquier otro solape se rechaza, y un error se anula sin salir del
  historial. El documento guardará el Id del valor que usó. Si el paquete lo marca `multiple`, admite varios valores a la vez y solo se
  comparan entre sí los iguales ([ADR-0029](0029-paquete-colombia.md)).
- **Alcance**: basta tener el permiso en algo de la empresa del tercero. Quien vende en una sucursal trabaja con los clientes de
  toda su empresa, y los comunes los alcanza cualquiera que tenga el permiso.
- **Cambiar el crédito es un permiso aparte** (`parties.credit.manage`): quien vende no decide cuánto se fía.
- **El saldo usado lo dirá Cartera** con `IPartyCreditUsage`; las listas de precios, `IPriceListDirectory`; los municipios,
  `IMunicipalityDirectory` de cada país. Hasta entonces el saldo es cero, no hay listas y el código de municipio no se comprueba.
- **Buscar sin tildes ni mayúsculas** lo hace PostgreSQL con la función `parties.fold`, la misma al guardar (columna generada
  `search_text`) y al buscar. .NET no puede: con `InvariantGlobalization` no descompone los caracteres.

## Consecuencias
- **Con RLS, la búsqueda no usa el índice trigram.** PostgreSQL aplica antes la política del tenant, porque la función de `LIKE` no
  está marcada `LEAKPROOF`: recorre los terceros del tenant. Medido con 200 000 terceros en el tenant: 39 ms así y 5 ms con el
  índice. Para usarlo, un superusuario debe ejecutar en cada shard:

  ```sql
  ALTER FUNCTION pg_catalog.textlike(text, text) LEAKPROOF;
  ```

  A cambio se afirma que `LIKE` nunca revela en un error datos de filas ocultas, y el cambio vale para toda la base. No se hace en la
  migración: el migrador no es superusuario y es una decisión de seguridad. El índice `ix_party_search` queda listo.
- La migración crea las extensiones `pg_trgm` y `btree_gin`. Son de confianza: basta con ser dueño de la base.
- `company_id`, `price_list_id` y los municipios no tienen clave foránea: son de otros módulos (ADR-0001).
- Los atributos `sample.*` son de ejemplo y solo se activan en Development. Colombia llega con su paquete (P25).

## Confirmación
`tests/Erp.UnitTests/Parties` y `tests/Erp.IntegrationTests/Parties`: duplicados (también simultáneos y por empresa), valor vigente en
una fecha, búsqueda sin tildes ni mayúsculas, crédito disponible, permisos, alcance y aislamiento entre tenants.
