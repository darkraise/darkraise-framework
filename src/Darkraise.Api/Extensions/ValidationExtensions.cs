using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Darkraise.Api.Extensions;

/// <summary>
/// Extension methods for configuring validation with DarkraiseApiBuilder.
/// </summary>
public static class ValidationExtensions
{
    /// <summary>
    /// Adds endpoint filter for automatic model validation using DataAnnotations.
    /// </summary>
    /// <param name="builder">The API builder.</param>
    /// <returns>The API builder for chaining.</returns>
    public static DarkraiseApiBuilder WithValidation(this DarkraiseApiBuilder builder)
    {
        // Register validation services if needed
        builder.Services.AddSingleton<IValidationService, DataAnnotationsValidationService>();
        return builder;
    }

    /// <summary>
    /// Adds a validation filter to a route handler.
    /// </summary>
    /// <typeparam name="T">The type to validate.</typeparam>
    /// <param name="handler">The route handler builder.</param>
    /// <returns>The route handler builder for chaining.</returns>
    public static RouteHandlerBuilder WithValidation<T>(this RouteHandlerBuilder handler)
    {
        return handler.AddEndpointFilter<ValidationFilter<T>>();
    }
}

/// <summary>
/// Service for validating objects.
/// </summary>
public interface IValidationService
{
    /// <summary>
    /// Validates an object and returns any validation errors.
    /// </summary>
    IEnumerable<ValidationResult> Validate(object instance);

    /// <summary>
    /// Returns true if the object is valid.
    /// </summary>
    bool IsValid(object instance);
}

/// <summary>
/// Validation service using DataAnnotations.
/// </summary>
internal sealed class DataAnnotationsValidationService : IValidationService
{
    public IEnumerable<ValidationResult> Validate(object instance)
    {
        var results = new List<ValidationResult>();
        var context = new ValidationContext(instance);
        Validator.TryValidateObject(instance, context, results, validateAllProperties: true);
        return results;
    }

    public bool IsValid(object instance)
    {
        var context = new ValidationContext(instance);
        return Validator.TryValidateObject(instance, context, null, validateAllProperties: true);
    }
}

/// <summary>
/// Endpoint filter that validates request body.
/// </summary>
/// <typeparam name="T">The type to validate.</typeparam>
internal sealed class ValidationFilter<T> : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var argument = context.Arguments.OfType<T>().FirstOrDefault();

        if (argument is not null)
        {
            var validationResults = new List<ValidationResult>();
            var validationContext = new ValidationContext(argument);

            if (!Validator.TryValidateObject(argument, validationContext, validationResults, validateAllProperties: true))
            {
                var errors = validationResults
                    .GroupBy(r => r.MemberNames.FirstOrDefault() ?? string.Empty)
                    .ToDictionary(
                        g => g.Key,
                        g => g.Select(r => r.ErrorMessage ?? "Validation error").ToArray());

                return Results.ValidationProblem(errors);
            }
        }

        return await next(context);
    }
}
