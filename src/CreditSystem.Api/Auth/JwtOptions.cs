using System.ComponentModel.DataAnnotations;

namespace CreditSystem.Api.Auth;

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    [Required] public string Issuer { get; init; } = null!;
    [Required] public string Audience { get; init; } = null!;

    // Outside local dev, supply through the Jwt__SigningKey environment variable.
    [Required, MinLength(32)] public string SigningKey { get; init; } = null!;

    [Range(1, 24 * 60)] public int AccessTokenLifetimeMinutes { get; init; } = 60;
}
