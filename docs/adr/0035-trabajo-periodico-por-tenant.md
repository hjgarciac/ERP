---
status: propuesto
date: 2026-12-27
---

# ADR-0035: Preguntar primero qué tenants tienen trabajo pendiente

## Contexto y problema
El worker revisa cada pocos segundos si hay importaciones por correr, envíos fiscales por hacer, reservas vencidas, costos por recalcular y resúmenes por
rehacer. Lo hacía entrando a cada tenant, uno por uno. Con 1.000 tenants y nada pendiente, eso ocupaba más de cuatro núcleos entre worker y
PostgreSQL. ¿Cómo revisar sin que el costo de no hacer nada crezca con los clientes?

## Factores de decisión
* Casi siempre, casi ningún tenant tiene algo pendiente.
* Ninguna consulta puede ver datos de otro tenant, tampoco la del worker (RLS).
* Un fallo al preguntar no puede dejar trabajo sin hacer.

## Opciones consideradas
* Entrar a cada tenant, más despacio.
* Una consulta sobre todos los tenants, con un rol que se salte RLS.
* Una tabla común donde cada módulo anote los tenants con trabajo.
* Una pregunta corta por tenant, muchas en un solo viaje.

## Decisión
Opción elegida: "Una pregunta corta por tenant, muchas en un solo viaje", porque conserva RLS y no agrega estado que pueda quedar desactualizado.

* Cada trabajo registra con `AddPendingTenants<T>(sql)` una consulta que devuelve alguna fila si el tenant tiene algo pendiente. Debe resolverse con un índice.
* `IPendingTenants<T>.ListAsync` manda por cada shard lotes de 200 tenants: fijar el tenant y preguntar, 200 veces, en una ida a la base.
* Solo se abre el alcance completo de los que respondieron que sí. El trabajo vuelve a comprobar: la respuesta es un aviso, no un permiso.
* Si un shard no responde a la pregunta, se recorren todos sus tenants, como antes, y queda en el log (evento 2602).

## Consecuencias
* Positivas:
  * Sin trabajo pendiente, cada trabajo revisa 1.000 tenants en cinco viajes a la base y no en varios miles.
  * Un trabajo periódico nuevo se escribe igual que los demás, más una consulta.
* Negativas:
  * La consulta repite la condición del trabajo. Si se cambia una y no la otra, el trabajo no corre: cada una tiene su prueba.
  * El costo sigue creciendo con los tenants, aunque mucho más despacio. Con decenas de miles por shard habrá que pasar a la tabla común.
