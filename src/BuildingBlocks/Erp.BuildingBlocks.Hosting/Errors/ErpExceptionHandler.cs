using Erp.BuildingBlocks.Errors;
using Erp.BuildingBlocks.Tenancy;
using Erp.BuildingBlocks.Validation;
using Erp.SharedKernel.Domain;
using Erp.SharedKernel.Results;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Erp.BuildingBlocks.Hosting.Errors;

/// <summary>
/// Convierte las excepciones en ProblemDetails con código estable. Las esperadas (dominio, validación, concurrencia)
/// llevan su código; cualquier otra responde 500 <c>internal.unexpected</c> sin detalles, que quedan solo en el log.
/// </summary>
internal sealed partial class ErpExceptionHandler(ILogger<ErpExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (exception is OperationCanceledException && httpContext.RequestAborted.IsCancellationRequested)
        {
            httpContext.Response.StatusCode = StatusCodes.Status499ClientClosedRequest;
            return true;
        }

        var (status, title, extensions) = Describe(exception);
        if (status >= StatusCodes.Status500InternalServerError)
        {
            LogUnexpected(logger, exception, httpContext.Request.Method, httpContext.Request.Path);
        }
        else
        {
            LogRejected(logger, status, (string)extensions[ErrorResults.CodeExtension]!, exception.Message);
        }

        await ErpProblems.WriteAsync(httpContext, status, title, extensions);
        return true;
    }

    private static (int Status, string Title, Dictionary<string, object?> Extensions) Describe(Exception exception) => exception switch
    {
        DomainException domain => From(ErrorResults.StatusCodeOf(domain.Error.Type), domain.Error),
        ValidationException validation => (
            StatusCodes.Status400BadRequest, CommonErrors.ValidationFailed.Message, ValidationProblem.Extensions(validation.Errors)),
        DbUpdateConcurrencyException concurrency => From(StatusCodes.Status409Conflict, WithEntity(concurrency)),
        TenantResolutionException tenant => From(
            StatusCodes.Status403Forbidden, new Error(tenant.Code, "Tenant no válido para esta petición.", ErrorType.Forbidden)),
        BadHttpRequestException request => From(request.StatusCode, CommonErrors.InvalidRequest),
        _ => From(StatusCodes.Status500InternalServerError, CommonErrors.Unexpected),
    };

    private static (int, string, Dictionary<string, object?>) From(int status, Error error) =>
        (status, error.Message, ErrorResults.Extensions(error));

    private static Error WithEntity(DbUpdateConcurrencyException exception) =>
        exception.Entries.Count > 0
            ? CommonErrors.ConcurrencyConflict.With("entity", exception.Entries[0].Metadata.ShortName())
            : CommonErrors.ConcurrencyConflict;

    [LoggerMessage(EventId = 2201, Level = LogLevel.Error, Message = "Error no controlado en {Method} {Path}.")]
    private static partial void LogUnexpected(ILogger logger, Exception exception, string method, string path);

    [LoggerMessage(EventId = 2202, Level = LogLevel.Information, Message = "Petición rechazada ({Status} {Code}): {Reason}")]
    private static partial void LogRejected(ILogger logger, int status, string code, string reason);
}

public static class ErrorHandlingExtensions
{
    public static IServiceCollection AddErpErrorHandling(this IServiceCollection services)
    {
        services.AddProblemDetails();
        // Un body ilegible lanza en todos los entornos (por defecto solo en Development) y responde request.invalid.
        services.Configure<Microsoft.AspNetCore.Routing.RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);
        services.AddExceptionHandler<ErpExceptionHandler>();
        return services;
    }

    /// <summary>Correlación y manejo de errores: primeros en el pipeline para cubrir todo lo demás.</summary>
    public static IApplicationBuilder UseErpErrorHandling(this IApplicationBuilder app)
    {
        app.UseMiddleware<RequestInfoMiddleware>();
        app.UseExceptionHandler();
        return app;
    }
}
