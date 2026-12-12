using System.ComponentModel.DataAnnotations;
using Erp.BuildingBlocks.Messaging.Outbox;
using Erp.BuildingBlocks.Persistence;
using Erp.SharedKernel.Domain;
using JasperFx;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Wolverine;
using Wolverine.EntityFrameworkCore;
using Wolverine.ErrorHandling;
using Wolverine.Persistence.Durability;
using Wolverine.Postgresql;
using Wolverine.RabbitMQ;
using Wolverine.Runtime;

namespace Erp.BuildingBlocks.Messaging;

/// <summary>Papel del proceso en la mensajería.</summary>
public enum MessagingRole
{
    /// <summary>Publica por el outbox; no consume colas ni recupera mensajes (Erp.Api).</summary>
    Publisher = 1,

    /// <summary>Consume las colas y reenvía lo que haya quedado pendiente en los outbox (Erp.Worker).</summary>
    Consumer = 2,
}

/// <summary>Sección <c>Messaging</c> de la configuración: reintentos de un mensaje que falla.</summary>
public sealed class MessagingOptions
{
    // Los valores por defecto van aparte: el binder agrega a una lista con elementos en lugar de reemplazarla.
    private static readonly TimeSpan[] DefaultCooldowns =
        [TimeSpan.FromMilliseconds(100), TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(2)];

    private static readonly TimeSpan[] DefaultScheduled =
        [TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30)];

    public const string SectionName = "Messaging";

    /// <summary>Reintentos inmediatos con pausa, para fallos breves (bloqueos, concurrencia, red).</summary>
    public IReadOnlyList<TimeSpan> RetryCooldowns { get; set; } = [];

    /// <summary>Reintentos programados después: el mensaje espera en la base sin ocupar la cola.</summary>
    public IReadOnlyList<TimeSpan> ScheduledRetries { get; set; } = [];

    internal TimeSpan[] EffectiveCooldowns => RetryCooldowns.Count > 0 ? [.. RetryCooldowns] : DefaultCooldowns;

    internal TimeSpan[] EffectiveScheduled => ScheduledRetries.Count > 0 ? [.. ScheduledRetries] : DefaultScheduled;
}

public static class ErpMessagingExtensions
{
    /// <summary>URI AMQP, p. ej. <c>amqp://usuario:clave@localhost:5672/erp</c>.</summary>
    public const string RabbitMqConnectionStringName = "RabbitMq";

    /// <summary>Cola de los eventos de integración. La declaran ambos hosts: publicar antes de que exista el consumidor no pierde nada.</summary>
    public const string IntegrationEventsQueue = "erp.integration-events";

    /// <summary>Cola de errores: mensajes que agotaron los reintentos, con la excepción en los headers.</summary>
    public const string ErrorQueue = "erp.integration-events.errors";

    /// <summary>Esquema de las tablas de outbox/inbox; lo crea la migración de infraestructura, no la aplicación.</summary>
    public const string StorageSchema = "wolverine";

    /// <summary>
    /// Mensajería del ERP: tenant en los mensajes (<see cref="WolverineTenancyExtensions.UseErpTenancy"/>), outbox e inbox
    /// en PostgreSQL —en el shard de cada tenant, para compartir transacción con sus datos—, RabbitMQ, reintentos con
    /// espera creciente y cola de errores. Exige registrar los módulos (<c>AddModules</c>) antes.
    /// </summary>
    public static WolverineOptions UseErpMessaging(this WolverineOptions options, IConfiguration configuration, MessagingRole role)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(configuration);
        options.UseErpTenancy();
        ConfigureStorage(options, configuration, role);
        ConfigureRabbitMq(options, configuration, role);
        ConfigureRetries(options, configuration.GetSection(MessagingOptions.SectionName).Get<MessagingOptions>() ?? new MessagingOptions());
        options.Services.AddErpOutbox();
        options.CodeGeneration.AlwaysUseServiceLocationFor<IIntegrationEventPublisher>();
        return options;
    }

    private static void ConfigureStorage(WolverineOptions options, IConfiguration configuration, MessagingRole role)
    {
        var platform = configuration.GetConnectionString(PersistenceServiceCollectionExtensions.PlatformConnectionStringName)
            ?? throw new InvalidOperationException("Falta la cadena de conexión 'ConnectionStrings:Platform'.");

        // El rol de la aplicación no tiene DDL: las tablas vienen de la migración de infraestructura.
        options.AutoBuildMessageStorageOnStartup = AutoCreate.None;
        var shards = new ShardConnectionStrings();
        options.PersistMessagesWithPostgresql(platform, StorageSchema).RegisterTenants(shards);
        ShardMessageStore.Replace(options.Services, shards);

        // Handlers con DbContext de módulo: cambios, outbox y marca de "procesado" en una sola transacción.
        options.UseEntityFrameworkCoreTransactions();
        options.Policies.AutoApplyTransactions();
        options.Policies.UseDurableInboxOnAllListeners();
        options.Policies.UseDurableOutboxOnAllSendingEndpoints();
        options.Policies.UseDurableLocalQueues();
        if (role == MessagingRole.Publisher)
        {
            // Recuperar y reenviar lo pendiente es trabajo de Erp.Worker.
            options.Durability.DurabilityAgentEnabled = false;
        }
    }

    private static void ConfigureRabbitMq(WolverineOptions options, IConfiguration configuration, MessagingRole role)
    {
        var uri = configuration.GetConnectionString(RabbitMqConnectionStringName) is { Length: > 0 } value
            ? new Uri(value)
            : throw new InvalidOperationException($"Falta la cadena de conexión 'ConnectionStrings:{RabbitMqConnectionStringName}'.");
        options.UseRabbitMq(uri)
            .AutoProvision()
            .UseQuorumQueues()
            .EnableEnhancedDeadLettering()
            .CustomizeDeadLetterQueueing(new DeadLetterQueue(ErrorQueue))
            // Sin límite de reentregas: RabbitMQ 4 descarta un mensaje tras 20 (reinicios, reconexiones); los reintentos los
            // cuenta el inbox. Se declara aquí para que ambos hosts usen los mismos argumentos, o el segundo no arranca.
            .DeclareQueue(IntegrationEventsQueue, queue => queue.Arguments["x-delivery-limit"] = -1);

        options.Publish(rule => rule.MessagesImplementing<IIntegrationEvent>().ToRabbitQueue(IntegrationEventsQueue));
        if (role == MessagingRole.Consumer)
        {
            options.ListenToRabbitQueue(IntegrationEventsQueue);
        }
    }

    private static void ConfigureRetries(WolverineOptions options, MessagingOptions settings)
    {
        // Reintentar no arregla una regla de negocio incumplida ni un mensaje mal formado.
        options.OnException<DomainException>().MoveToErrorQueue();
        options.OnException<ValidationException>().MoveToErrorQueue();
        options.OnAnyException()
            .RetryWithCooldown(settings.EffectiveCooldowns)
            .Then.ScheduleRetry(settings.EffectiveScheduled)
            .Then.MoveToErrorQueue();
    }
}
