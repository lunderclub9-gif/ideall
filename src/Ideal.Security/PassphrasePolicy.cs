using Ideal.Contracts;
namespace Ideal.Security;

/// <summary>
/// Minimum rules for the owner passphrase (spec v2 §7.2). The passphrase protects the
/// portable wrap of the data key: it is the only secret that survives a disk failure, so
/// it is validated before the vault is written rather than after.
/// </summary>
public static class PassphrasePolicy
{
    public const int MinimumLength = 12;

    private static readonly string[] TooCommon =
    [
        "motdepasse", "password", "azerty", "qwerty", "123456", "ideal", "admin", "letmein", "soleil"
    ];

    public static IReadOnlyList<string> Validate(string? passphrase, string? confirmation)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(passphrase))
        {
            errors.Add("La phrase de passe est obligatoire.");
            return errors;
        }

        if (passphrase.Length < MinimumLength)
            errors.Add($"La phrase de passe doit contenir au moins {MinimumLength} caracteres.");

        if (!string.Equals(passphrase, confirmation, StringComparison.Ordinal))
            errors.Add("Les deux saisies ne correspondent pas.");

        var lower = passphrase.ToLowerInvariant();
        if (TooCommon.Any(lower.Contains))
            errors.Add("Cette phrase de passe est trop courante.");

        if (passphrase.Distinct().Count() < 5)
            errors.Add("La phrase de passe doit contenir au moins 5 caracteres differents.");

        return errors;
    }
}
