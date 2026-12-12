using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Erp.BuildingBlocks.Persistence;

/// <summary>
/// Interceptor scoped que se agrega a los DbContext de módulo (shard del tenant) desde otro building block, p. ej. el
/// outbox de mensajería. Se registra en DI como este tipo.
/// </summary>
public interface IModuleSaveInterceptor : IInterceptor;
