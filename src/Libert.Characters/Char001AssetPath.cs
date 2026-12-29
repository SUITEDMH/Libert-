namespace Libert.Characters;

/// <summary>
/// Validates the relative paths stored in a CHAR-001 manifest. A path always
/// names a file below the sprites directory and can never escape that folder.
/// </summary>
public static class Char001AssetPath
{
    /// <summary>The manifest prefix shared by every generated sprite path.</summary>
    public const string SpritePrefix = "sprites/";

    /// <summary>
    /// Validates a manifest path written with forward slashes and returns it
    /// unchanged. Absolute paths, empty or hidden segments, dot segments,
    /// drive/URI syntax and paths outside the sprites folder are refused
    /// instead of being repaired silently.
    /// </summary>
    public static bool TryNormalize(string? path, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(path)
            || !string.Equals(path, path.Trim(), StringComparison.Ordinal))
            return false;

        var value = path;
        if (value.Length == 0
            || value[0] == '/'
            || value.Contains('\\')
            || value.Contains('\0')
            || value.Contains(':'))
            return false;

        var segments = value.Split('/');
        if (segments.Length < 2
            || segments.Any(segment => segment.Length == 0
                || segment[0] == '.'
                || segment.Any(character => !IsSafeCharacter(character)))
            || !string.Equals(segments[0], "sprites", StringComparison.Ordinal))
            return false;

        normalized = value;
        return true;
    }

    private static bool IsSafeCharacter(char character)
        => character is >= 'a' and <= 'z'
            or >= 'A' and <= 'Z'
            or >= '0' and <= '9'
            or '_' or '-' or '.';
}
