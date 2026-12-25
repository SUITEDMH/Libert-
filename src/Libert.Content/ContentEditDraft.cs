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

    /// <summary>A date staged for the document itself, or null when untouched.</summary>
    private string? _date;

    /// <summary>Number of distinct values waiting for a save, the date included.</summary>
    public int Count => _changes.Count + (_date is null ? 0 : 1);

    /// <summary>True when nothing has changed since the last save or cancel.</summary>
    public bool IsEmpty => _changes.Count == 0 && _date is null;

    /// <summary>The date staged for the document, or null when it was not touched.</summary>
    public string? Date => _date;

    /// <summary>Records a new date for the document, replacing the one staged before.</summary>
    public void StageDate(string date)
    {
        if (!string.IsNullOrWhiteSpace(date))
            _date = date.Trim();
    }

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

    /// <summary>Forgets every staged change, the date included.</summary>
    public void Clear()
    {
        _changes.Clear();
        _date = null;
    }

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

        if (_date is not null)
        {
            var dated = editor.SetDate(_date);
            if (dated.IsFailure)
                return dated;
        }

        foreach (var (slot, value) in _changes)
        {
            var set = editor.SetParameter(slot.EntryId, slot.Key, value);
            if (set.IsFailure)
                return set;
        }

        return Result.Success();
    }
}
