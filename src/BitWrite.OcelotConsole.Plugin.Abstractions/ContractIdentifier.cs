namespace BitWrite.OcelotConsole.Plugin.Abstractions;

/// <summary>
/// Shared validation for stable contract identifiers.
/// </summary>
/// <remarks>
/// Identifiers are ASCII-only, case-sensitive, and limited to 128 characters.
/// They must start and end with a letter or digit and may contain letters,
/// digits, dots, hyphens, and underscores. The host never normalizes an
/// identifier: the value an author declares is the value persisted and matched.
/// </remarks>
internal static class ContractIdentifier
{
    internal const int MaxLength = 128;

    internal static bool IsValid(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > MaxLength)
        {
            return false;
        }

        if (!IsLetterOrDigit(value[0]) || !IsLetterOrDigit(value[^1]))
        {
            return false;
        }

        foreach (var character in value)
        {
            if (!IsAllowed(character))
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsAllowed(char character) =>
        IsLetterOrDigit(character) || character is '.' or '-' or '_';

    private static bool IsLetterOrDigit(char character) =>
        character is >= 'a' and <= 'z'
            or >= 'A' and <= 'Z'
            or >= '0' and <= '9';
}
