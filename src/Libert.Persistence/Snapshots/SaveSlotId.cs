namespace Libert.Persistence.Snapshots;

/// <summary>
/// Stable identifier of a player save slot. Slot ids are metadata, not session
/// identifiers: several slots can contain saves of the same session.
/// </summary>
public readonly record struct SaveSlotId
{
    private SaveSlotId(string value) => Value = value;

    public string Value { get; }

    public static SaveSlotId Default => new("default");

    public static SaveSlotId New() => new($"slot-{Guid.NewGuid():N}");

    public bool IsEmpty => string.IsNullOrWhiteSpace(Value);

    public static SaveSlotId Parse(string value)
        => TryParse(value, out var slot)
            ? slot
            : throw new ArgumentException("The save slot id is invalid.", nameof(value));

    public static bool TryParse(string? value, out SaveSlotId slot)
    {
        slot = default;
        if (string.IsNullOrWhiteSpace(value)
            || value.Length > 64
            || !string.Equals(value, value.Trim(), StringComparison.Ordinal)
            || value.Any(char.IsControl))
        {
            return false;
        }

        slot = new SaveSlotId(value);
        return true;
    }

    public override string ToString() => Value ?? string.Empty;
}
