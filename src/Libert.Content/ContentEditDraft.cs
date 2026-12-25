using Libert.Core.Results;

namespace Libert.Content;

/// <summary>
/// The changes someone has made in the editor but not saved yet. Kept apart from
/// the widgets for three reasons: looking at another entry must not throw them
/// away, several entries can be changed before a single save, and this way the
/// behaviour has tests instead of needing a running game.
/// </summary>
public sealed class ContentEditDraft
{
    private readonly Dictionary<Slot, string> _changes = [];

    /// <summary>Number of distinct values waiting for a save.</summary>
    public int Count => _changes.Count;

    /// <summary>True when nothing has changed since the last save or cancel.</summary>
    public bool IsEmpty => _changes.Count == 0;

    private readonly record struct Slot(string EntryId, string Key);

    /// <summary>Records a value, replacing the one staged before for the same slot.</summary>
    public void Stage(string entryId, string key, string value)
    {
        if (string.IsNullOrWhiteSpace(entryId) || string.IsNullOrWhiteSpace(key))
            return;
        _changes[new Slot(entryId, key)] = value;
    }

    /// <summary>Value staged for a slot, or null when the document still holds it.</summary>
    public string? Staged(string entryId, string key)
        => _changes.TryGetValue(new Slot(entryId, key), out var value) ? value : null;

    /// <summary>Forgets every staged change.</summary>
    public void Clear() => _changes.Clear();

    /// <summary>Entries touched by at least one staged change.</summary>
    public IEnumerable<string> TouchedEntries()
        => _changes.Keys.Select(slot => slot.EntryId).Distinct(StringComparer.Ordinal);

    /// <summary>
    /// Hands every staged value to the editor, in the order they were made, and
    /// stops at the first refusal. The document is not saved here: the caller
    /// decides, which is what keeps an aborted run from writing anything.
    /// </summary>
    public Result ApplyTo(ContentEditor editor)
    {
        ArgumentNullException.ThrowIfNull(editor);

        foreach (var (slot, value) in _changes)
        {
            var set = editor.SetParameter(slot.EntryId, slot.Key, value);
            if (set.IsFailure)
                return set;
        }

        return Result.Success();
    }
}
