using System.Globalization;
using System.Text.Json.Nodes;
using Godot;
using Libert.Content;

namespace Libert.Host;

// One field per parameter, chosen from what the document says the parameter is:
// a slider for a colour component, a bounded box for a number, a switch for a
// boolean, a text box otherwise. Each row reads its value back as the text the
// content editor parses, and can take a value again.
public partial class ContentEditorPanel
{
    private Control BuildRow(string entryId, string key, JsonNode? node)
    {
        var parameter = node as JsonObject;
        var valueNode = parameter?["value"] ?? node;
        var original = AsText(valueNode);

        var holder = new VBoxContainer();
        holder.AddThemeConstantOverride("separation", 2);

        var line = new HBoxContainer();
        line.AddThemeConstantOverride("separation", 8);
        holder.AddChild(line);

        var name = new Label
        {
            Text = ContentVocabulary.ParameterName(key),
            CustomMinimumSize = new Vector2(168, 0),
            TooltipText = key
        };
        line.AddChild(name);

        var unit = ContentVocabulary.ParameterUnit(key);
        Row row;

        if (ContentVocabulary.IsColourComponent(key))
        {
            row = ColourRow(entryId, key, original, line);
        }
        else if (parameter?["min"] is JsonNode low && parameter["max"] is JsonNode high
            && IsNumber(valueNode))
        {
            row = NumberRow(entryId, key, original, line, low, high, unit);
        }
        else if (valueNode is JsonValue boolean && boolean.TryGetValue<bool>(out var flag))
        {
            row = ToggleRow(entryId, key, original, line, flag);
        }
        else
        {
            row = TextRow(entryId, key, original, line, unit);
        }

        var help = ContentVocabulary.ParameterHelp(key);
        if (!string.IsNullOrEmpty(help))
        {
            var note = new Label
            {
                Text = help,
                AutowrapMode = TextServer.AutowrapMode.WordSmart
            };
            note.AddThemeFontSizeOverride("font_size", 11);
            note.AddThemeColorOverride("font_color", Quiet);
            holder.AddChild(note);
        }

        _currentRows.Add(row);
        return holder;
    }
    private Row ColourRow(string entryId, string key, string original, HBoxContainer line)
    {
        var slider = new HSlider
        {
            MinValue = 0,
            MaxValue = 1,
            Step = 0.01,
            Value = ToDouble(original),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0, 18)
        };
        var shown = new Label
        {
            Text = original,
            CustomMinimumSize = new Vector2(46, 0)
        };
        line.AddChild(slider);
        line.AddChild(shown);

        slider.ValueChanged += value =>
        {
            var text = Number(value);
            shown.Text = text;
            UpdateSwatch();
            Stage(entryId, key, text);
        };

        return new Row
        {
            Key = key,
            Original = original,
            Read = () => slider.Value.ToString("0.##", CultureInfo.InvariantCulture),
            Write = text =>
            {
                var number = ToDouble(text);
                slider.SetValueNoSignal(number);
                shown.Text = Number(number);
            }
        };
    }
    private Row NumberRow(string entryId, string key, string original, HBoxContainer line,
        JsonNode low, JsonNode high, string unit)
    {
        var minimum = ToDouble(low.ToJsonString());
        var maximum = ToDouble(high.ToJsonString());
        var whole = IsWholeNumber(original) && IsWholeNumber(low.ToJsonString())
            && IsWholeNumber(high.ToJsonString());
        var step = whole ? 1d : 0.01d;

        var field = new SpinBox
        {
            MinValue = minimum,
            MaxValue = maximum,
            Step = step,
            Value = ToDouble(original),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        line.AddChild(field);

        var range = whole
            ? $"de {(long)minimum} à {(long)maximum}"
            : $"de {Number(minimum)} à {Number(maximum)}";
        var bounds = new Label
        {
            Text = string.IsNullOrEmpty(unit) ? range : $"{range} {unit}"
        };
        bounds.AddThemeFontSizeOverride("font_size", 11);
        bounds.AddThemeColorOverride("font_color", Quiet);
        line.AddChild(bounds);

        field.ValueChanged += value => Stage(entryId, key, Number(value));

        return new Row
        {
            Key = key,
            Original = original,
            Read = () => Number(field.Value),
            Write = text => field.SetValueNoSignal(ToDouble(text))
        };
    }
    private Row ToggleRow(string entryId, string key, string original, HBoxContainer line,
        bool flag)
    {
        var box = new CheckBox
        {
            Text = flag ? "oui" : "non",
            ButtonPressed = flag
        };
        line.AddChild(box);
        box.Toggled += pressed =>
        {
            box.Text = pressed ? "oui" : "non";
            Stage(entryId, key, pressed ? "true" : "false");
        };

        return new Row
        {
            Key = key,
            Original = original,
            Read = () => box.ButtonPressed ? "true" : "false",
            Write = text =>
            {
                var pressed = bool.TryParse(text, out var parsed) && parsed;
                box.SetPressedNoSignal(pressed);
                box.Text = pressed ? "oui" : "non";
            }
        };
    }
    private Row TextRow(string entryId, string key, string original, HBoxContainer line,
        string unit)
    {
        var field = new LineEdit
        {
            Text = original,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        line.AddChild(field);
        if (!string.IsNullOrEmpty(unit))
        {
            var note = new Label { Text = unit };
            note.AddThemeFontSizeOverride("font_size", 11);
            note.AddThemeColorOverride("font_color", Quiet);
            line.AddChild(note);
        }

        field.TextChanged += text => Stage(entryId, key, text);

        return new Row
        {
            Key = key,
            Original = original,
            Read = () => field.Text,
            Write = text =>
            {
                _filling = true;
                field.Text = text;
                _filling = false;
            }
        };
    }
    private static string AsText(JsonNode? node)
    {
        if (node is null)
            return string.Empty;
        if (node is JsonValue value && value.TryGetValue<string>(out var text))
            return text;
        return node.ToJsonString();
    }
    private static bool IsNumber(JsonNode? node)
        => node is JsonValue value
            && (value.TryGetValue<decimal>(out _) || value.TryGetValue<double>(out _));
    private static bool IsWholeNumber(string text)
        => decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture,
            out var parsed) && parsed == decimal.Truncate(parsed);
    private static double ToDouble(string? text)
        => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture,
            out var parsed)
            ? parsed
            : 0d;
    private static string Number(double value)
        => IsWholeNumber(value.ToString(CultureInfo.InvariantCulture))
            ? ((long)Math.Round(value)).ToString(CultureInfo.InvariantCulture)
            : value.ToString("0.##", CultureInfo.InvariantCulture);
}
