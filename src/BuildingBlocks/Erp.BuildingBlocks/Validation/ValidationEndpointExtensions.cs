using Erp.BuildingBlocks.Errors;
using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Erp.BuildingBlocks.Validation;

public static class ValidationEndpointExtensions
{
    /// <summary>
    /// Valida el argumento <typeparamref name="TRequest"/> con su <see cref="IValidator{T}"/> antes de ejecutar el
    /// endpoint; si falla, 400 <c>validation.failed</c> con los errores por campo. Los validadores de cada módulo se
    /// registran solos (<c>AddModules</c>); si falta, el endpoint no se construye.
    /// </summary>
    public static RouteHandlerBuilder WithValidation<TRequest>(this RouteHandlerBuilder builder)
        where TRequest : class
    {
        ArgumentNullException.ThrowIfNull(builder);
        return builder.AddEndpointFilterFactory((factory, next) =>
        {
            if (factory.ApplicationServices.GetService<IServiceProviderIsService>()?.IsService(typeof(IValidator<TRequest>)) != true)
            {
                throw new InvalidOperationException(
                    $"No hay un IValidator<{typeof(TRequest).Name}> registrado para {factory.MethodInfo.Name}.");
            }

            return context => ValidateAsync<TRequest>(context, next);
        });
    }

    private static async ValueTask<object?> ValidateAsync<TRequest>(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
        where TRequest : class
    {
        if (context.Arguments.OfType<TRequest>().FirstOrDefault() is not { } request)
        {
            return CommonErrors.InvalidRequest.ToProblem();
        }

        var validator = context.HttpContext.RequestServices.GetRequiredService<IValidator<TRequest>>();
        var validation = await validator.ValidateAsync(request, context.HttpContext.RequestAborted);
        return validation.IsValid
            ? await next(context)
            : Results.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: CommonErrors.ValidationFailed.Message,
                extensions: ValidationProblem.Extensions(validation.Errors));
    }
}
