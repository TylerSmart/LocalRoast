using System.Text;

namespace App.Core.Authentication;

public static class JwtSecretValidator
{
    public const int MinimumProductionSecretBytes = 32;

    public static bool IsSafeProductionSecret(string? secret)
    {
        if (string.IsNullOrWhiteSpace(secret))
        {
            return false;
        }

        var trimmed = secret.Trim();
        if (Encoding.UTF8.GetByteCount(trimmed) < MinimumProductionSecretBytes)
        {
            return false;
        }

        if (string.Equals(trimmed, "REPLACE_ME", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (
            trimmed.Contains("Must_Be_Overridden", StringComparison.OrdinalIgnoreCase)
            || trimmed.Contains("Development_Super_Secret", StringComparison.OrdinalIgnoreCase)
        )
        {
            return false;
        }

        return true;
    }

    public static void EnsureValidProductionSecret(string? secret)
    {
        if (!IsSafeProductionSecret(secret))
        {
            throw new InvalidOperationException(
                "Authentication:Jwt:Secret is missing, shorter than 32 bytes, or still set to a placeholder/development default. "
                    + "Set Authentication__Jwt__Secret via environment variable or configuration to a cryptographically random secret of at least 32 characters before starting in Production."
            );
        }
    }
}
