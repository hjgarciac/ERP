---
status: propuesto
date: 2026-12-12
---
# ADR-0012: Planes, medición de uso, feature flags y parámetros

## Contexto
Cada tenant contrata un plan y puede sumar complementos o excepciones temporales. Cambiarlo debe notarse al instante, sin
desplegar. Aparte, hay funciones que se encienden poco a poco y comportamientos que cada tenant ajusta.

## Decisión
- **Tres mecanismos que no se mezclan.** *Derecho*: lo que el tenant paga. *Feature flag*: si una función nueva ya se le
  muestra. *Parámetro*: cómo se comporta lo que ya usa. Apagar un flag no cambia el plan.
- **Derechos = plan + complementos + excepciones vigentes hoy.** Una excepción solo concede, con motivo y fecha de fin.
  El contrato vive en la base de plataforma, con RLS; cada cambio de plan cierra la suscripción anterior y abre otra.
- **El plan se comprueba al autorizar** (ADR-0011): un módulo no contratado responde 403 `platform.module_not_licensed` a
  cualquiera, también a un administrador. Los endpoints no tienen que hacer nada.
- **El uso se mide por eventos y nunca bloquea.** Los módulos publican `UsageRecorded` por outbox y el Worker suma en el
  contador del mes, en la misma transacción que marca el mensaje como recibido: un reintento no cuenta doble. Al superar el
  porcentaje de aviso queda una alerta por métrica y mes. Los documentos fiscales cuentan en el mes de su fecha, en la zona
  horaria de la sucursal (la envía quien los emite); lo demás, en el mes UTC.
- **Flags**: un porcentaje general y, por tenant, «siempre» o «nunca». El reparto depende del nombre del flag y del tenant:
  subir el porcentaje añade tenants y no quita ninguno. Todos nacen apagados.
- **Parámetros**: cada módulo los declara en código con tipo, valor por defecto, niveles y validación. Se lee sucursal →
  empresa → tenant → defecto. Cambiar un valor cierra el vigente y abre otro; ese es el historial.
- **Caché en Redis** por tenant y área, con la «generación» del ADR-0011. Cambiar los datos la descarta; sin Redis se lee de
  la base.

## Uso en un módulo
- Nada para el plan: basta `.RequirePermission(...)`. Para una función concreta, `IEntitlements.GetAsync` y `HasFeature`.
- `services.AddFeatureFlags(modulo, flag)` y `.RequireFeatureFlag(flag)` en el endpoint.
- `services.AddParameters(modulo, parametro)` e `IParameters.GetAsync(parametro, alcance)`.
- Publicar `UsageRecorded` al emitir un documento fiscal o guardar un archivo.

## Consecuencias
- Si Redis no responde justo al cambiar un plan o un flag, el dato anterior puede valer hasta un minuto.
- Los límites de los planes semilla son de ejemplo (`TODO-COMERCIAL`). Los de empresas y sucursales se guardan, pero nadie
  los comprueba hasta P13.
- Documentos fiscales y almacenamiento marcan cero hasta que existan los módulos que los publican.
- Hasta P13 el panel solo edita el nivel de tenant; la jerarquía está probada con un módulo de prueba.
