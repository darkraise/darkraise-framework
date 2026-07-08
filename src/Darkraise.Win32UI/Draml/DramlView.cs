namespace Darkraise.Win32UI.Draml;

using System.Diagnostics.CodeAnalysis;
using Darkraise.Win32UI.Controls;

/// <summary>
/// A view built from draml markup: the root control plus a name scope for the
/// <c>Name</c>-annotated controls in it.
/// </summary>
/// <remarks>
/// Control construction is table-driven (<see cref="DramlRegistry"/>) and trim-safe;
/// <c>{Bind ...}</c> and <c>Command="..."</c> reflect over the supplied DataContext, so
/// NativeAOT apps using them should root the DataContext assembly
/// (<c>&lt;TrimmerRootAssembly Include="MyApp" /&gt;</c>) — the same guidance as ViewModel scanning.
/// </remarks>
public sealed class DramlView
{
    private readonly Dictionary<string, Control> _names;

    internal DramlView(Control root, Dictionary<string, Control> names)
    {
        Root = root;
        _names = names;
    }

    public Control Root { get; }

    public IReadOnlyDictionary<string, Control> Names => _names;

    public T Find<T>(string name)
        where T : Control =>
        _names.TryGetValue(name, out var control)
            ? control as T
                ?? throw new InvalidOperationException(
                    $"Control '{name}' is a {control.GetType().Name}, not the requested {typeof(T).Name}."
                )
            : throw new KeyNotFoundException($"No control named '{name}' in this draml view.");

    /// <summary>Parses draml markup and builds its control tree.</summary>
    [RequiresUnreferencedCode("draml {Bind ...} and Command=... resolve DataContext members via reflection.")]
    public static DramlView Parse(string xml, object? dataContext = null)
    {
        ArgumentNullException.ThrowIfNull(xml);
        return DramlBuilder.Build(xml, dataContext);
    }

    /// <summary>Loads a .draml file and builds its control tree.</summary>
    [RequiresUnreferencedCode("draml {Bind ...} and Command=... resolve DataContext members via reflection.")]
    public static DramlView LoadFile(string path, object? dataContext = null) => Parse(File.ReadAllText(path), dataContext);

    /// <summary>
    /// Loads a .draml file and rebuilds it on every save — the live-edit loop for views-as-data.
    /// The initial parse runs synchronously (and throws on invalid markup); later rebuilds arrive
    /// via <paramref name="onRebuilt"/> on the UI thread while the pump runs. Parse errors during
    /// rebuilds go to <paramref name="onError"/> (keeping the last good view), or to the UI
    /// dispatch-exception boundary when no handler is given. Dispose the returned watcher to stop.
    /// Swapping the previous <see cref="Root"/> out of its container disposes it as usual.
    /// </summary>
    [RequiresUnreferencedCode("draml {Bind ...} and Command=... resolve DataContext members via reflection.")]
    public static IDisposable WatchFile(
        string path,
        object? dataContext,
        Action<DramlView> onRebuilt,
        Action<DramlParseException>? onError = null
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(onRebuilt);

        var fullPath = Path.GetFullPath(path);
        onRebuilt(LoadFile(fullPath, dataContext));
        return new DramlFileWatcher(fullPath, dataContext, onRebuilt, onError);
    }
}
