---
status: propuesto
date: 2026-12-31
---

# ADR-0038: Ofrecer a cada tenant solo las opciones de sus países

## Contexto y problema
Los paquetes de país se instalan para toda la instalación (ADR-0028). Las reglas, los documentos y los reportes ya salen del paquete de cada empresa, pero
los tipos de identificación, los atributos y las categorías fiscales y las fuentes de tasas eran listas de todos los paquetes. Con uno solo no se notaba. Al
instalar el segundo, los tenants del primer país verían opciones ajenas y podrían elegirlas por error. ¿Cómo se agrega un país sin que lo noten los demás?

## Factores de decisión
* Con los paquetes de hoy no puede cambiar nada para ningún tenant.
* Los terceros y los productos son del tenant, no de una empresa: no hay una sola empresa a la que preguntar el país.
* Un paquete en construcción debe poder probarse en la instalación real sin exponer datos fiscales sin validar.

## Opciones consideradas
* Filtrar por los países de las empresas del tenant.
* Que el administrador elija los países de su tenant.
* Una instalación por país.

## Decisión
Opción elegida: "Filtrar por los países de las empresas del tenant". No agrega configuración y el dato ya existe. Elegirlos a mano es un paso más que se puede
olvidar, y una instalación por país impide tener empresas en dos países.

**Qué se ofrece** (`ITenantCountries`, en el núcleo)

| Empresas del tenant | Se ofrecen |
|---|---|
| En uno o varios países con paquete | Esos países, aunque la empresa aún no lo haya activado |
| Ninguna, o todas en países sin paquete | Todos, salvo los que estén en vista previa |

* Lo que no es de ningún país se ofrece siempre.
* Lo que no se ofrece tampoco se acepta al guardar. Lo que un tercero, un producto o un tipo de tasa ya tenía se conserva y se puede seguir editando.
* Con un solo país instalado la respuesta no depende de las empresas, y no se leen.

**Vista previa** (`"preview": true` en el manifiesto)
* Un paquete así solo lo ven y lo activan los tenants de prueba, y sus opciones aparecen solo si una empresa lo tiene activo.
* Es optativo y distinto de estar en construcción (`0.x`): `co` es 0.2.0, se usa y no lo lleva.
* Desde la 1.0.0 no se admite: el proceso no arranca.

## Consecuencias
* Positivas:
  * Instalar un país no cambia los formularios de quien no trabaja en él.
  * Un paquete se puede integrar a `main` por partes sin que lo vea un cliente.
* Negativas:
  * Un tenant sin empresas, o con empresas solo en países sin paquete, verá los de todos los paquetes estables.
  * Para registrar la identificación de un tercero extranjero se usa un tipo genérico, sin validación de su país.
  * Si un tenant deja de ser de prueba con un paquete en vista previa activo, no podrá editar esa empresa hasta que el paquete sea estable.

## Confirmación
* `CountryIsolationTests`: con la plantilla `xx` como segundo país, las respuestas a un tenant colombiano son idénticas, byte por byte, a las de una Api que
  solo tiene `co`; lo ajeno se rechaza; lo asignado se conserva; una empresa de cada país en el mismo tenant calcula con sus reglas; y la vista previa.
* `TenantCountriesTests`: cada fila de la tabla.
* El job `other-country-untouched` del CI impide que una rama `feat/ve-*` cambie el paquete de Colombia o sus pruebas.
