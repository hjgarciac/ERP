# src/BuildingBlocks

Kernel compartido por todos los módulos: tenancy, outbox, auditoría, errores (ProblemDetails),
paginación por cursor, idempotencia y motor de reglas.

Reglas:
- No depende de ningún módulo.
- No menciona países, impuestos, organismos ni formatos legales concretos (ver CLAUDE.md, regla 3).

## Piezas transversales

| Necesidad | Qué usar |
|-----------|----------|
| Publicar un evento de integración | `record` en `.Contracts` que implemente `IIntegrationEvent`; `IIntegrationEventPublisher.Publish(evento)` **antes** de `SaveChangesAsync`. Si la transacción falla, no se publica. Entrega "al menos una vez". |
| Escritura idempotente | `.RequireIdempotency<TRequest>()`. Misma clave con otro body → 422; la respuesta se repite durante 24 h. Con `retryExternalFailures: true`, un 502 no se guarda (solo para operaciones repetibles). |
| Auditoría | Automática en todo `ModuleDbContext` (`audit.audit_log`). `IsAuditSensitive()` oculta el valor; `ExcludeFromAudit("motivo")` excluye la entidad. `ExecuteUpdate`, `ExecuteDelete` y el SQL crudo no se auditan solos. |
| Evento de seguridad | `ISecurityLog.WriteAsync(...)` (`audit.security_log`), en su propia transacción. Los que vienen de otro sistema, con `SecurityEventImporter` (no repite ids). |
| Quién llama | `IUserContext`: ficha del usuario en el tenant (id, idioma, zona horaria) y sesión. `ICurrentUser.UserId` es el `sub` del token. |
| Alcance, límites y aprobaciones | `.RequirePermissionInAnyScope(permiso)` y filtrar con `IAccessControl.GetAllowedScopesAsync` + `WhereInScope`; `AuthorizeAsync` para un registro ya leído; `AuthorizeValueAsync` para un límite; `ISegregationOfDuties` al aprobar. Ver ADR-0011. |
| Punto de lectura de un proceso | `ICheckpointStore` (`infra.process_checkpoint`, base de plataforma); solo avanza. `HoldAsync` anota aparte lo que quedó pendiente. |
| Errores | `throw new DomainException(error)` o `error.ToProblem()`. El código (`inventory.insufficient_stock`) es contrato; el texto se traduce con `messageKey` (`errors.` + código) y `args`. |
| Validación | `AbstractValidator<T>` en el módulo (se registra solo) y `.WithValidation<T>()` en el endpoint. |
| Listas | `Keyset.For<T>().Descending(...).Unique(x => x.Id)` con `ToCursorPageAsync` (EF Core) o `QueryCursorPageAsync` (Dapper). |
| Concurrencia en maestros | `UseXminConcurrency()` en la configuración; `GetVersion` al leer y `ExpectVersion` al editar → 409 `concurrency.conflict`. |
| Migración que rompe la versión anterior | Primero agregar y en otra entrega quitar. Al quitar, `[ContractMigration("desde qué versión no se usa")]`; sin él, las pruebas de arquitectura la rechazan. |
| Tabla particionada por mes | En la migración: `PARTITION BY RANGE`, `EnableTenantRowLevelSecurity` y `EnableMonthlyPartitions`. Erp.Worker crea las particiones con 3 meses de margen. |
| Regla configurable (impuesto, aprobación, límite) | Declarar un `RuleDefinition` con `AddRuleDefinitions` y evaluar con `IRuleEvaluator`; el documento guarda la versión usada. Ver [módulo Rules](../Modules/Rules/README.md). |
