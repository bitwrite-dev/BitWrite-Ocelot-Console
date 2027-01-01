using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;

namespace BitWrite.OcelotConsole.Gateway.Ocelot;

/// <summary>
/// Registers the Gateway's built-in JWT bearer handler using the same validation
/// contract as the Control Plane token issuer.
/// </summary>
/// <remarks>
/// The handler is registered only when a signing key is configured. This keeps
/// Gateway installations that serve only anonymous Routes independent of JWT
/// secrets. A Snapshot that references <c>Bearer</c> without this configuration
/// is rejected by Ocelot's candidate validation before the Request Gate is drained.
/// The signing key must be shared with the token issuer and supplied through a
/// deployment secret or environment variable, never as a source-controlled value.
/// </remarks>
public static class NativeJwtBearerAuthenticationExtensions
{
    /// <summary>
    /// Registers Ocelot's native <c>Bearer</c> authentication scheme when the
    /// Gateway has the token issuer's shared JWT settings.
    /// </summary>
    /// <param name="services">Gateway service collection.</param>
    /// <param name="configuration">Gateway configuration.</param>
    /// <returns>The same service collection.</returns>
    /// <exception cref="InvalidOperationException">
    /// The signing key is present but invalid, or its issuer/audience settings are missing.
    /// </exception>
    public static IServiceCollection AddNativeJwtBearerAuthentication(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        var signingKey = configuration["Security:SigningKey"];
        if (string.IsNullOrWhiteSpace(signingKey))
        {
            // No placeholder scheme: an authenticated Route cannot activate until
            // the real issuer key has been configured on this Gateway Node.
            return services;
        }

        var issuer = configuration["Security:Issuer"];
        var audience = configuration["Security:Audience"];
        if (string.IsNullOrWhiteSpace(issuer) || string.IsNullOrWhiteSpace(audience))
        {
            throw new InvalidOperationException(
                "Security:Issuer and Security:Audience must be configured when Security:SigningKey is set.");
        }

        var keyBytes = Encoding.UTF8.GetBytes(signingKey);
        if (keyBytes.Length < 32)
        {
            throw new InvalidOperationException(
                "Security:SigningKey must contain at least 32 UTF-8 bytes for the HS256 signing algorithm.");
        }

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                options.MapInboundClaims = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    ValidIssuer = issuer,
                    ValidAudience = audience,
                    IssuerSigningKey = new SymmetricSecurityKey(keyBytes),
                    ClockSkew = TimeSpan.Zero,
                    RoleClaimType = "role",
                };
            });

        return services;
    }
}
