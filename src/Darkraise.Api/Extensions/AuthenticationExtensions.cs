using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;

namespace Darkraise.Api.Extensions;

/// <summary>
/// Extension methods for configuring authentication with DarkraiseApiBuilder.
/// </summary>
public static class AuthenticationExtensions
{
    /// <summary>
    /// Adds JWT Bearer authentication with configuration from appsettings.
    /// Expects "Authentication:Jwt" section with Authority, Audience, etc.
    /// </summary>
    /// <param name="builder">The API builder.</param>
    /// <returns>The API builder for chaining.</returns>
    public static DarkraiseApiBuilder WithJwtAuthentication(this DarkraiseApiBuilder builder)
    {
        var jwtSection = builder.Configuration.GetSection("Authentication:Jwt");

        builder.Services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(opts =>
            {
                opts.Authority = jwtSection["Authority"];
                opts.Audience = jwtSection["Audience"];

                if (bool.TryParse(jwtSection["RequireHttpsMetadata"], out var requireHttps))
                {
                    opts.RequireHttpsMetadata = requireHttps;
                }

                opts.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true
                };
            });

        builder.Services.AddAuthorization();

        builder.UseMiddleware(app =>
        {
            app.UseAuthentication();
            app.UseAuthorization();
        });

        return builder;
    }

    /// <summary>
    /// Adds JWT Bearer authentication with custom configuration.
    /// </summary>
    /// <param name="builder">The API builder.</param>
    /// <param name="configure">JWT Bearer configuration action.</param>
    /// <returns>The API builder for chaining.</returns>
    public static DarkraiseApiBuilder WithJwtAuthentication(
        this DarkraiseApiBuilder builder,
        Action<JwtBearerOptions> configure)
    {
        builder.Services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(configure);

        builder.Services.AddAuthorization();

        builder.UseMiddleware(app =>
        {
            app.UseAuthentication();
            app.UseAuthorization();
        });

        return builder;
    }

    /// <summary>
    /// Adds authentication with custom scheme configuration.
    /// </summary>
    /// <param name="builder">The API builder.</param>
    /// <param name="defaultScheme">The default authentication scheme.</param>
    /// <param name="configure">Authentication configuration action.</param>
    /// <returns>The API builder for chaining.</returns>
    public static DarkraiseApiBuilder WithAuthentication(
        this DarkraiseApiBuilder builder,
        string defaultScheme,
        Action<AuthenticationBuilder> configure)
    {
        var authBuilder = builder.Services.AddAuthentication(defaultScheme);
        configure(authBuilder);
        builder.Services.AddAuthorization();

        builder.UseMiddleware(app =>
        {
            app.UseAuthentication();
            app.UseAuthorization();
        });

        return builder;
    }

    /// <summary>
    /// Adds authorization with custom policies.
    /// </summary>
    /// <param name="builder">The API builder.</param>
    /// <param name="configure">Authorization configuration action.</param>
    /// <returns>The API builder for chaining.</returns>
    public static DarkraiseApiBuilder WithAuthorization(
        this DarkraiseApiBuilder builder,
        Action<AuthorizationOptions> configure)
    {
        builder.Services.AddAuthorization(configure);
        return builder;
    }
}
