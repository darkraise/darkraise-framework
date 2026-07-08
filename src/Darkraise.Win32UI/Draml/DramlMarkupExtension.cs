namespace Darkraise.Win32UI.Draml;

using Darkraise.Win32UI.Binding;
using Darkraise.Win32UI.Controls;

/// <summary>
/// A registered handler for <c>{Name argument}</c> attribute syntax. Runs once per usage at
/// parse time; throw <see cref="FormatException"/> for invalid arguments (the loader converts
/// it to a positioned <see cref="DramlParseException"/>).
/// </summary>
public delegate void DramlMarkupExtension(DramlExtensionContext context);

/// <summary>
/// The attribute site a markup extension is applied to: push values with
/// <see cref="ApplyValue"/> (now, and again later for live extensions like <c>{Token}</c>),
/// and tie any subscription's lifetime to the control with <see cref="Track"/>.
/// </summary>
public sealed class DramlExtensionContext
{
    private readonly Action<object?> _applyValue;

    internal DramlExtensionContext(
        Control target,
        string attributeName,
        string argument,
        object? dataContext,
        Action<object?> applyValue
    )
    {
        Target = target;
        AttributeName = attributeName;
        Argument = argument;
        DataContext = dataContext;
        _applyValue = applyValue;
    }

    public Control Target { get; }

    public string AttributeName { get; }

    /// <summary>Everything after the extension name, e.g. <c>Primary.Base</c> in <c>{Token Primary.Base}</c>. Empty when absent.</summary>
    public string Argument { get; }

    public object? DataContext { get; }

    public void ApplyValue(object? value) => _applyValue(value);

    /// <summary>Disposes with the control's window tree (same registry as bindings).</summary>
    public void Track(IDisposable disposable) => BindingExtensions.Track(Target, disposable);
}

internal sealed class DramlDisposable(Action dispose) : IDisposable
{
    public void Dispose() => dispose();
}
