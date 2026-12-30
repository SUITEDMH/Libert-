namespace Libert.Persistence.Snapshots;

/// <summary>
/// Player-facing name of one save. Names are labels, not identifiers: several
/// snapshots may have the same name, and renaming one never changes its identity.
/// </summary>
public readonly record struct SaveName
{
    public const int MaxLength = 64;

    private SaveName(string value) => Value = value;

    public string Value { get; }

    public static SaveName Parse(string value)
        => TryParse(value, out var name)
            ? name
            : throw new ArgumentException("The save name is invalid.", nameof(value));

    /// <summary>
    /// Accepts a non-empty name of at most 64 characters. Whitespace-only names
    /// and control characters are refused; the value is otherwise kept verbatim.
    /// </summary>
    public static bool TryParse(string? value, out SaveName name)
    {
        name = default;
        if (string.IsNullOrWhiteSpace(value)
            || value.Length > MaxLength
            || value.Any(char.IsControl))
        {
            return false;
        }

        name = new SaveName(value);
        return true;
    }

    public override string ToString() => Value ?? string.Empty;
}
