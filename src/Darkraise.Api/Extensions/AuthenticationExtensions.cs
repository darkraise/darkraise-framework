using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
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
        var authority = jwtSection["Authority"];
        var audience = jwtSection["Audience"];

        // Fail at startup rather than at request time. Without an Authority every token fails
        // validation, so the API boots cleanly and then answers 401 to everything — a failure
        // that looks like a client problem and takes far longer to diagnose than a bad start.
        if (string.IsNullOrWhiteSpace(authority) || string.IsNullOrWhiteSpace(audience))
        {
            throw new InvalidOperationException(
                "JWT authentication requires 'Authentication:Jwt:Authority' and 'Authentication:Jwt:Audience' "
                    + "to be configured. Set both, or do not call WithJwtAuthentication()."
            );
        }

        builder
            .Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(opts =>
            {
                opts.Authority = authority;
                opts.Audience = audience;

                if (bool.TryParse(jwtSection["RequireHttpsMetadata"], out var requireHttps) && !requireHttps)
                {
                    // Disabling HTTPS metadata sends bearer tokens over plaintext. Allow it only
                    // outside Production so a stray appsettings value cannot weaken a live API.
                    if (builder.Environment.IsProduction())
                    {
                        throw new InvalidOperationException(
                            "'Authentication:Jwt:RequireHttpsMetadata' cannot be disabled in the Production environment."
                        );
                    }

                    opts.RequireHttpsMetadata = false;
                }

                opts.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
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
    public static DarkraiseApiBuilder WithJwtAuthentication(this DarkraiseApiBuilder builder, Action<JwtBearerOptions> configure)
    {
        builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(configure);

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
        Action<AuthenticationBuilder> configure
    )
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
    public static DarkraiseApiBuilder WithAuthorization(this DarkraiseApiBuilder builder, Action<AuthorizationOptions> configure)
    {
        builder.Services.AddAuthorization(configure);
        return builder;
    }
}
