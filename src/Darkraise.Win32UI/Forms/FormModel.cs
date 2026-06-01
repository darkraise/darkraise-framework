namespace Darkraise.Win32UI.Forms;

/// <summary>
/// Minimal form-model abstraction — mirrors the surface area of the web
/// template's <c>packages/ui/src/forms</c> binding layer. A FormModel
/// holds named fields with values, errors, and dirty/touched state;
/// the <see cref="Submit"/> hook fires when the consumer wants to
/// commit, after running registered validators.
/// </summary>
/// <remarks>
/// First-cut: pure data model — control binding (e.g. tying a TextBox's
/// Text to a field's Value) is application code today. A
/// <c>FormFieldBinder</c> that auto-wires controls lands in a follow-up
/// once the framework has a generic two-way-binding facility beyond
/// the existing INotifyPropertyChanged path.
/// </remarks>
public class FormModel
{
    private readonly System.Collections.Generic.Dictionary<string, FormField> _fields = new();

    public FormField AddField(string name, string initialValue = "")
    {
        var f = new FormField(name, initialValue);
        _fields[name] = f;
        return f;
    }

    public FormField? GetField(string name) => _fields.TryGetValue(name, out var f) ? f : null;

    public bool Validate()
    {
        bool valid = true;
        foreach (var f in _fields.Values)
        {
            f.Error = null;
            foreach (var v in f.Validators)
            {
                var err = v(f.Value);
                if (err is not null)
                {
                    f.Error = err;
                    valid = false;
                    break;
                }
            }
        }
        return valid;
    }

    public System.Collections.Generic.IReadOnlyDictionary<string, FormField> Fields => _fields;

    public event System.Action<FormModel>? Submitted;

    public void Submit()
    {
        if (!Validate())
            return;
        Submitted?.Invoke(this);
    }
}

public class FormField
{
    public FormField(string name, string initialValue)
    {
        Name = name;
        Value = initialValue;
    }

    public string Name { get; }
    public string Value { get; set; }
    public string? Error { get; set; }
    public bool Touched { get; set; }

    public System.Collections.Generic.List<System.Func<string, string?>> Validators { get; } = [];

    public FormField Required(string message = "Required")
    {
        Validators.Add(v => string.IsNullOrWhiteSpace(v) ? message : null);
        return this;
    }

    public FormField MinLength(int n, string? message = null)
    {
        Validators.Add(v => v.Length < n ? (message ?? $"Min {n} characters") : null);
        return this;
    }

    public FormField Matches(System.Text.RegularExpressions.Regex pattern, string message)
    {
        Validators.Add(v => !pattern.IsMatch(v) ? message : null);
        return this;
    }
}
