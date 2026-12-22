namespace Darkraise.Samples.WebViewer;

using System.Globalization;
using System.Text;
using System.Text.Json;
using Darkraise.Win32UI.Controls.Web;

/// <summary>
/// The steps of a scenario file, <c>{"steps": [...]}</c>, as <c>tools/webview/reference.mjs</c> runs them in Chrome:
/// <c>hover</c>, <c>click</c>, <c>key</c>, <c>type</c> into a field, a <c>range</c>'s value, <c>scroll</c> of the page or of a
/// container, and <c>advance</c>, which lets the page's timers run for that many milliseconds.
/// </summary>
internal static class WebScenario
{
    /// <summary>Reads a scenario file's steps; throws <see cref="FormatException"/> for a file without a steps list.</summary>
    public static IReadOnlyList<JsonElement> Read(string path)
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(path));
        if (
            document.RootElement.ValueKind != JsonValueKind.Object
            || !document.RootElement.TryGetProperty("steps", out JsonElement steps)
            || steps.ValueKind != JsonValueKind.Array
        )
            throw new FormatException($"{path}: a scenario is an object with a \"steps\" list");
        return [.. steps.EnumerateArray().Select(step => step.Clone())];
    }

    /// <summary>Runs one step on the view; returns why it could not, or null when it ran.</summary>
    public static async Task<string?> ApplyAsync(WebView view, JsonElement step)
    {
        if (step.ValueKind != JsonValueKind.Object || step.EnumerateObject().Count() != 1)
            return $"a step is an object with one member: {step}";
        JsonProperty only = step.EnumerateObject().First();
        JsonElement value = only.Value;
        switch (only.Name)
        {
            case "hover":
                return view.HoverElement(value.GetString() ?? "") ? null : $"nothing to hover matches {value}";
            case "click":
                return view.ClickElement(value.GetString() ?? "") ? null : $"nothing to click matches {value}";
            case "key":
                view.PressKey(value.GetString() ?? "");
                return null;
            case "type":
                if (!view.FocusElement(value.GetProperty("selector").GetString() ?? ""))
                    return $"nothing to type into matches {value}";
                foreach (Rune character in (value.GetProperty("text").GetString() ?? "").EnumerateRunes())
                    view.PressKey(character.ToString());
                return null;
            case "range":
                return view.SetFieldValue(value.GetProperty("selector").GetString() ?? "", value.GetProperty("value").ToString())
                    ? null
                    : $"no field matches {value}";
            case "advance":
                await Task.Delay(TimeSpan.FromMilliseconds(value.GetDouble()));
                return null;
            case "scroll":
                string selector = value.GetProperty("selector").GetString() ?? "";
                float x = value.GetProperty("x").GetSingle(),
                    y = value.GetProperty("y").GetSingle();
                return view.ScrollTo(selector == "page" ? null : selector, x, y)
                    ? null
                    : string.Create(CultureInfo.InvariantCulture, $"{selector} does not scroll to {x}, {y}");
            default:
                return $"unknown step \"{only.Name}\"";
        }
    }
}
