using System.Globalization;
using System.Text.Json.Nodes;
using Godot;
using Libert.Content;

namespace Libert.Host;

// The list of entries and the two ways of narrowing it: a word, or a kind. The
// search ignores case and accents, so "epoque" finds "Époque" and "meteo" finds
// "Météo", which is how someone types when they are not reading code.
public partial class ContentEditorPanel
{
    private void FillCategories()
    {
        var previous = SelectedCategory();
        _categories.Clear();
        _categories.AddItem("Toutes les catégories");
        _categories.SetItemMetadata(0, string.Empty);

        if (_contents is not null)
        {
            var seen = new List<string>();
            foreach (var node in _contents)
            {
                if (node is JsonObject entry
                    && entry["category"]?.GetValue<string>() is { } category
                    && !seen.Contains(category))
                    seen.Add(category);
            }

            seen.Sort(StringComparer.Ordinal);
            foreach (var category in seen)
            {
                var at = _categories.ItemCount;
                _categories.AddItem(ContentVocabulary.CategoryName(category));
                _categories.SetItemMetadata(at, category);
            }
        }

        if (!string.IsNullOrEmpty(previous))
        {
            for (var index = 0; index < _categories.ItemCount; index++)
            {
                if (_categories.GetItemMetadata(index).AsString() == previous)
                {
                    _categories.Select(index);
                    break;
                }
            }
        }
    }
    private string SelectedCategory()
        => _categories.ItemCount == 0
            ? string.Empty
            : _categories.GetItemMetadata(Math.Max(0, _categories.Selected)).AsString();
    private void ApplyFilter()
    {
        _visible.Clear();
        _entries.Clear();

        if (_contents is null)
            return;

        var wanted = _search.Text.Trim();
        var category = SelectedCategory();

        for (var index = 0; index < _contents.Count; index++)
        {
            if (_contents[index] is not JsonObject entry)
                continue;

            var id = entry["id"]?.GetValue<string>() ?? string.Empty;
            var kind = entry["category"]?.GetValue<string>() ?? string.Empty;
            if (!string.IsNullOrEmpty(category) && kind != category)
                continue;

            var label = entry["parameters"] is JsonObject parameters
                && parameters["label"] is JsonObject labelObject
                    ? labelObject["value"]?.GetValue<string>()
                    : null;
            var name = ContentVocabulary.EntryName(id, label);

            if (!string.IsNullOrEmpty(wanted) && !Matches(name, id, kind, wanted))
                continue;

            var settings = entry["parameters"] is JsonObject fields ? fields.Count : 0;
            _visible.Add(new EntryRef(index, id, kind, name, settings));
        }

        // Category first, in the order the catalogue lists them, then the name:
        // that is the order in which someone looks for something.
        _visible.Sort((left, right) =>
        {
            var byCategory = CategoryRank(left.Category).CompareTo(CategoryRank(right.Category));
            return byCategory != 0
                ? byCategory
                : string.Compare(left.Name, right.Name, StringComparison.CurrentCultureIgnoreCase);
        });

        foreach (var entry in _visible)
        {
            var at = _entries.AddItem($"{entry.Name}  ·  "
                + $"{ContentVocabulary.CategoryName(entry.Category)}"
                + (entry.Settings == 0 ? string.Empty : $"  ·  {entry.Settings}"));
            _entries.SetItemTooltip(at, entry.Settings == 1
                ? "1 réglage"
                : $"{entry.Settings} réglages");
        }

        if (_selectedId is not null)
            RevealSelection(_selectedId);
        else if (_visible.Count > 0)
        {
            _entries.Select(0);
            SelectEntry(_visible[0].Index);
        }
        else
        {
            _entryTitle.Text = "Aucun élément ne correspond";
            _entryId.Text = string.Empty;
            _swatch.Visible = false;
            ClearChildren(_rows);
            _currentRows.Clear();
        }
    }
    /// <summary>Grouping order of the categories: the order of the catalogue.</summary>
    private static int CategoryRank(string category)
        => Enum.TryParse<ContentCategory>(category, ignoreCase: true, out var parsed)
            ? (int)parsed
            : int.MaxValue;

    private static bool Matches(string name, string id, string category, string wanted)
    {
        var compare = CultureInfo.InvariantCulture.CompareInfo;
        const CompareOptions options =
            CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        return compare.IndexOf(name, wanted, options) >= 0
            || compare.IndexOf(id, wanted, options) >= 0
            || compare.IndexOf(category, wanted, options) >= 0;
    }
}
