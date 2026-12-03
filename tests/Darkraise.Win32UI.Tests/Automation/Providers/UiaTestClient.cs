using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Darkraise.Win32UI.Tests.Automation.Providers;

/// <summary>
/// A UI Automation client for provider tests. It holds <c>CUIAutomation8</c> through generated COM on one dedicated
/// MTA thread, and every call into UI Automation, from this class, <see cref="UiaElement"/> or an event recording, runs
/// on that thread.
/// </summary>
/// <remarks>
/// A provider in the test process answers on its window's thread. A client call made from that thread would wait for
/// itself; a call from the dedicated MTA thread lets UI Automation send the request to the window's pump instead.
/// </remarks>
internal sealed partial class UiaTestClient : IDisposable
{
    const uint CLSCTX_INPROC_SERVER = 0x1;
    const uint COINIT_MULTITHREADED = 0x0;
    static readonly Guid ClsidCUIAutomation8 = new("e22ad333-b25f-460c-83d0-0581107395c9");
    static readonly TimeSpan CallTimeout = TimeSpan.FromSeconds(10);

    internal static readonly StrategyBasedComWrappers ComWrappers = new();

    readonly BlockingCollection<Action> _work = new();
    readonly Thread _thread;
    readonly IUIAutomation _automation;
    bool _disposed;

    public UiaTestClient()
    {
        _thread = new Thread(Pump) { IsBackground = true, Name = nameof(UiaTestClient) };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
        _automation = Run(CreateAutomation);
    }

    public UiaElement ElementFromHandle(nint hwnd) => Run(() => new UiaElement(this, _automation.ElementFromHandle(hwnd)));

    /// <summary>The first descendant of <paramref name="root"/> whose AutomationId is <paramref name="id"/>, or null.</summary>
    public UiaElement? FindByAutomationId(UiaElement root, string id) =>
        Run(() =>
        {
            var value = ComVariant.Create(id);
            try
            {
                var condition = _automation.CreatePropertyCondition(UiaIds.AutomationIdProperty, value);
                var found = root.Native.FindFirst(UiaIds.TreeScopeDescendants, condition);
                return found is null ? null : new UiaElement(this, found);
            }
            finally
            {
                value.Dispose();
            }
        });

    /// <summary>The children of <paramref name="element"/> in the raw view, in order.</summary>
    public IReadOnlyList<UiaElement> Children(UiaElement element) =>
        Run(() =>
        {
            var walker = _automation.get_RawViewWalker();
            var children = new List<UiaElement>();
            for (
                var child = walker.GetFirstChildElement(element.Native);
                child is not null;
                child = walker.GetNextSiblingElement(child)
            )
                children.Add(new UiaElement(this, child));
            return children;
        });

    /// <summary>The raw-view parent of <paramref name="element"/>, or null at the desktop root.</summary>
    public UiaElement? Parent(UiaElement element) =>
        Run(() =>
        {
            var parent = _automation.get_RawViewWalker().GetParentElement(element.Native);
            return parent is null ? null : new UiaElement(this, parent);
        });

    /// <summary>
    /// Records the automation events <paramref name="eventIds"/>, the property changes <paramref name="propertyIds"/>
    /// and, when <paramref name="structureChanges"/> is set, the structure changes raised in <paramref name="scope"/>
    /// of <paramref name="element"/> until the recording is disposed.
    /// </summary>
    public unsafe UiaEventRecording RecordEvents(
        UiaElement element,
        IReadOnlyList<int> eventIds,
        IReadOnlyList<int>? propertyIds = null,
        bool structureChanges = false,
        int scope = UiaIds.TreeScopeSubtree
    )
    {
        var recording = new UiaEventRecording();
        var automationSink = new AutomationEventSink(this, recording);
        var propertySink = new PropertyChangedSink(this, recording);
        var structureSink = new StructureChangedSink(this, recording);
        var properties = propertyIds?.ToArray() ?? [];
        Run(() =>
        {
            foreach (var eventId in eventIds)
                _automation.AddAutomationEventHandler(eventId, element.Native, scope, 0, automationSink);
            if (properties.Length > 0)
            {
                fixed (int* first = properties)
                    _automation.AddPropertyChangedEventHandlerNativeArray(
                        element.Native,
                        scope,
                        0,
                        propertySink,
                        first,
                        properties.Length
                    );
            }
            if (structureChanges)
                _automation.AddStructureChangedEventHandler(element.Native, scope, 0, structureSink);
        });
        recording.Unregister = () =>
            Run(() =>
            {
                foreach (var eventId in eventIds)
                    _automation.RemoveAutomationEventHandler(eventId, element.Native, automationSink);
                if (properties.Length > 0)
                    _automation.RemovePropertyChangedEventHandler(element.Native, propertySink);
                if (structureChanges)
                    _automation.RemoveStructureChangedEventHandler(element.Native, structureSink);
            });
        return recording;
    }

    /// <summary>Records every focus change on the desktop until the recording is disposed.</summary>
    public UiaEventRecording RecordFocusChanges()
    {
        var recording = new UiaEventRecording();
        var sink = new FocusChangedSink(this, recording);
        Run(() => _automation.AddFocusChangedEventHandler(0, sink));
        recording.Unregister = () => Run(() => _automation.RemoveFocusChangedEventHandler(sink));
        return recording;
    }

    /// <summary>Runs <paramref name="call"/> on the client thread and returns its result or rethrows its exception.</summary>
    internal T Run<T>(Func<T> call)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (Thread.CurrentThread == _thread)
            return call();

        T result = default!;
        ExceptionDispatchInfo? failure = null;
        // Not disposed: after a timeout the queued call may still set it.
        var done = new ManualResetEventSlim();
        _work.Add(() =>
        {
            try
            {
                result = call();
            }
            catch (Exception exception)
            {
                failure = ExceptionDispatchInfo.Capture(exception);
            }
            finally
            {
                done.Set();
            }
        });
        if (!done.Wait(CallTimeout))
            throw new TimeoutException($"A UI Automation call did not return within {CallTimeout.TotalSeconds} seconds.");
        failure?.Throw();
        return result;
    }

    internal void Run(Action call) =>
        Run(() =>
        {
            call();
            return 0;
        });

    public void Dispose()
    {
        if (_disposed)
            return;
        Run(() =>
        {
            _automation.RemoveAllEventHandlers();
            ((ComObject)(object)_automation).FinalRelease();
        });
        _disposed = true;
        _work.CompleteAdding();
        _thread.Join(CallTimeout);
    }

    IUIAutomation CreateAutomation()
    {
        var iid = typeof(IUIAutomation).GUID;
        Marshal.ThrowExceptionForHR(CoCreateInstance(ClsidCUIAutomation8, 0, CLSCTX_INPROC_SERVER, iid, out var pointer));
        try
        {
            return (IUIAutomation)ComWrappers.GetOrCreateObjectForComInstance(pointer, CreateObjectFlags.UniqueInstance);
        }
        finally
        {
            Marshal.Release(pointer);
        }
    }

    void Pump()
    {
        var initialized = CoInitializeEx(0, COINIT_MULTITHREADED) >= 0;
        try
        {
            foreach (var call in _work.GetConsumingEnumerable())
                call();
        }
        finally
        {
            if (initialized)
                CoUninitialize();
        }
    }

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid clsid, nint outer, uint context, in Guid iid, out nint pointer);

    [LibraryImport("ole32.dll")]
    private static partial int CoInitializeEx(nint reserved, uint coInit);

    [LibraryImport("ole32.dll")]
    private static partial void CoUninitialize();
}

/// <summary>An element read through <see cref="UiaTestClient"/>; every member runs on the client thread.</summary>
internal sealed partial class UiaElement
{
    readonly UiaTestClient _client;

    internal UiaElement(UiaTestClient client, IUIAutomationElement native)
    {
        _client = client;
        Native = native;
    }

    internal IUIAutomationElement Native { get; }

    public string? CurrentName => _client.Run(() => Native.get_CurrentName());

    public string? CurrentAutomationId => _client.Run(() => Native.get_CurrentAutomationId());

    public int CurrentControlType => _client.Run(() => Native.get_CurrentControlType());

    public string? CurrentLocalizedControlType => _client.Run(() => Native.get_CurrentLocalizedControlType());

    public string? CurrentClassName => _client.Run(() => Native.get_CurrentClassName());

    public string? CurrentHelpText => _client.Run(() => Native.get_CurrentHelpText());

    public string? CurrentFrameworkId => _client.Run(() => Native.get_CurrentFrameworkId());

    public int CurrentProcessId => _client.Run(() => Native.get_CurrentProcessId());

    public nint CurrentNativeWindowHandle => _client.Run(() => Native.get_CurrentNativeWindowHandle());

    public bool CurrentIsEnabled => _client.Run(() => Native.get_CurrentIsEnabled() != 0);

    public bool CurrentHasKeyboardFocus => _client.Run(() => Native.get_CurrentHasKeyboardFocus() != 0);

    public bool CurrentIsKeyboardFocusable => _client.Run(() => Native.get_CurrentIsKeyboardFocusable() != 0);

    public bool CurrentIsPassword => _client.Run(() => Native.get_CurrentIsPassword() != 0);

    public bool CurrentIsOffscreen => _client.Run(() => Native.get_CurrentIsOffscreen() != 0);

    public bool CurrentIsControlElement => _client.Run(() => Native.get_CurrentIsControlElement() != 0);

    public bool CurrentIsContentElement => _client.Run(() => Native.get_CurrentIsContentElement() != 0);

    /// <summary>The bounding rectangle in physical screen pixels.</summary>
    public UiaRect CurrentBoundingRectangle => _client.Run(() => Native.get_CurrentBoundingRectangle());

    public void SetFocus() => _client.Run(Native.SetFocus);

    /// <summary>The element's runtime id, read from the provider on every call.</summary>
    public unsafe int[] RuntimeId =>
        _client.Run(() =>
        {
            var array = Native.GetRuntimeId();
            if (array == 0)
                return Array.Empty<int>();
            try
            {
                Marshal.ThrowExceptionForHR(SafeArrayGetUBound(array, 1, out var upper));
                int* data;
                Marshal.ThrowExceptionForHR(SafeArrayAccessData(array, (void**)&data));
                var ids = new ReadOnlySpan<int>(data, upper + 1).ToArray();
                _ = SafeArrayUnaccessData(array);
                return ids;
            }
            finally
            {
                _ = SafeArrayDestroy(array);
            }
        });

    /// <summary>Whether the element answers for the pattern <paramref name="patternId"/> (a <see cref="UiaIds"/> value).</summary>
    public bool Supports(int patternId) =>
        _client.Run(() =>
        {
            var pointer = Native.GetCurrentPattern(patternId);
            if (pointer == 0)
                return false;
            Marshal.Release(pointer);
            return true;
        });

    public void Invoke() => WithPattern<IUIAutomationInvokePattern, int>(UiaIds.InvokePattern, p => Done(p.Invoke));

    public void Toggle() => WithPattern<IUIAutomationTogglePattern, int>(UiaIds.TogglePattern, p => Done(p.Toggle));

    /// <summary>0 off, 1 on, 2 indeterminate.</summary>
    public int ToggleState => WithPattern<IUIAutomationTogglePattern, int>(UiaIds.TogglePattern, p => p.get_CurrentToggleState());

    public string? Value => WithPattern<IUIAutomationValuePattern, string?>(UiaIds.ValuePattern, p => p.get_CurrentValue());

    public bool IsValueReadOnly =>
        WithPattern<IUIAutomationValuePattern, bool>(UiaIds.ValuePattern, p => p.get_CurrentIsReadOnly() != 0);

    public void SetValue(string value) =>
        WithPattern<IUIAutomationValuePattern, int>(UiaIds.ValuePattern, p => Done(() => p.SetValue(value)));

    public void Select() => WithPattern<IUIAutomationSelectionItemPattern, int>(UiaIds.SelectionItemPattern, p => Done(p.Select));

    public void AddToSelection() =>
        WithPattern<IUIAutomationSelectionItemPattern, int>(UiaIds.SelectionItemPattern, p => Done(p.AddToSelection));

    public void RemoveFromSelection() =>
        WithPattern<IUIAutomationSelectionItemPattern, int>(UiaIds.SelectionItemPattern, p => Done(p.RemoveFromSelection));

    public bool IsSelected =>
        WithPattern<IUIAutomationSelectionItemPattern, bool>(UiaIds.SelectionItemPattern, p => p.get_CurrentIsSelected() != 0);

    public bool CanSelectMultiple =>
        WithPattern<IUIAutomationSelectionPattern, bool>(UiaIds.SelectionPattern, p => p.get_CurrentCanSelectMultiple() != 0);

    public IReadOnlyList<UiaElement> Selection =>
        WithPattern<IUIAutomationSelectionPattern, IReadOnlyList<UiaElement>>(
            UiaIds.SelectionPattern,
            p => Unpack(p.GetCurrentSelection())
        );

    public UiaElement? SelectionContainer =>
        WithPattern<IUIAutomationSelectionItemPattern, UiaElement?>(
            UiaIds.SelectionItemPattern,
            p => Wrap(p.get_CurrentSelectionContainer())
        );

    public void Expand() =>
        WithPattern<IUIAutomationExpandCollapsePattern, int>(UiaIds.ExpandCollapsePattern, p => Done(p.Expand));

    public void Collapse() =>
        WithPattern<IUIAutomationExpandCollapsePattern, int>(UiaIds.ExpandCollapsePattern, p => Done(p.Collapse));

    /// <summary>0 collapsed, 1 expanded, 2 partially expanded, 3 leaf.</summary>
    public int ExpandCollapseState =>
        WithPattern<IUIAutomationExpandCollapsePattern, int>(
            UiaIds.ExpandCollapsePattern,
            p => p.get_CurrentExpandCollapseState()
        );

    public void ScrollIntoView() =>
        WithPattern<IUIAutomationScrollItemPattern, int>(UiaIds.ScrollItemPattern, p => Done(p.ScrollIntoView));

    public int GridRow => WithPattern<IUIAutomationGridItemPattern, int>(UiaIds.GridItemPattern, p => p.get_CurrentRow());

    public int GridColumn => WithPattern<IUIAutomationGridItemPattern, int>(UiaIds.GridItemPattern, p => p.get_CurrentColumn());

    public UiaElement? ContainingGrid =>
        WithPattern<IUIAutomationGridItemPattern, UiaElement?>(UiaIds.GridItemPattern, p => Wrap(p.get_CurrentContainingGrid()));

    public IReadOnlyList<UiaElement> ColumnHeaderItems =>
        WithPattern<IUIAutomationTableItemPattern, IReadOnlyList<UiaElement>>(
            UiaIds.TableItemPattern,
            p => Unpack(p.GetCurrentColumnHeaderItems())
        );

    public IReadOnlyList<UiaElement> RowHeaderItems =>
        WithPattern<IUIAutomationTableItemPattern, IReadOnlyList<UiaElement>>(
            UiaIds.TableItemPattern,
            p => Unpack(p.GetCurrentRowHeaderItems())
        );

    public int GridRowCount => WithPattern<IUIAutomationGridPattern, int>(UiaIds.GridPattern, p => p.get_CurrentRowCount());

    public int GridColumnCount => WithPattern<IUIAutomationGridPattern, int>(UiaIds.GridPattern, p => p.get_CurrentColumnCount());

    public UiaElement GetItem(int row, int column) =>
        WithPattern<IUIAutomationGridPattern, UiaElement>(
            UiaIds.GridPattern,
            p => new UiaElement(_client, p.GetItem(row, column))
        );

    public IReadOnlyList<UiaElement> ColumnHeaders =>
        WithPattern<IUIAutomationTablePattern, IReadOnlyList<UiaElement>>(
            UiaIds.TablePattern,
            p => Unpack(p.GetCurrentColumnHeaders())
        );

    /// <summary>Percentages of the scroll range; -1 leaves that axis alone.</summary>
    public void SetScrollPercent(double horizontal, double vertical) =>
        WithPattern<IUIAutomationScrollPattern, int>(
            UiaIds.ScrollPattern,
            p => Done(() => p.SetScrollPercent(horizontal, vertical))
        );

    public double VerticalScrollPercent =>
        WithPattern<IUIAutomationScrollPattern, double>(UiaIds.ScrollPattern, p => p.get_CurrentVerticalScrollPercent());

    public bool IsModal => WithPattern<IUIAutomationWindowPattern, bool>(UiaIds.WindowPattern, p => p.get_CurrentIsModal() != 0);

    public void CloseWindow() => WithPattern<IUIAutomationWindowPattern, int>(UiaIds.WindowPattern, p => Done(p.Close));

    public bool IsVerticallyScrollable =>
        WithPattern<IUIAutomationScrollPattern, bool>(UiaIds.ScrollPattern, p => p.get_CurrentVerticallyScrollable() != 0);

    TResult WithPattern<TPattern, TResult>(int patternId, Func<TPattern, TResult> use)
        where TPattern : class =>
        _client.Run(() =>
        {
            var iid = typeof(TPattern).GUID;
            var pointer = Native.GetCurrentPatternAs(patternId, iid);
            if (pointer == 0)
                throw new InvalidOperationException($"The element does not support pattern {patternId}.");
            TPattern pattern;
            try
            {
                pattern = (TPattern)
                    UiaTestClient.ComWrappers.GetOrCreateObjectForComInstance(pointer, CreateObjectFlags.UniqueInstance);
            }
            finally
            {
                Marshal.Release(pointer);
            }
            try
            {
                return use(pattern);
            }
            finally
            {
                ((ComObject)(object)pattern).FinalRelease();
            }
        });

    UiaElement? Wrap(IUIAutomationElement? element) => element is null ? null : new UiaElement(_client, element);

    List<UiaElement> Unpack(IUIAutomationElementArray? array)
    {
        if (array is null)
            return [];
        var elements = new List<UiaElement>();
        for (var index = 0; index < array.get_Length(); index++)
            elements.Add(new UiaElement(_client, array.GetElement(index)));
        return elements;
    }

    static int Done(Action action)
    {
        action();
        return 0;
    }

    [LibraryImport("oleaut32.dll")]
    private static partial int SafeArrayGetUBound(nint array, uint dimension, out int upperBound);

    [LibraryImport("oleaut32.dll")]
    private static unsafe partial int SafeArrayAccessData(nint array, void** data);

    [LibraryImport("oleaut32.dll")]
    private static partial int SafeArrayUnaccessData(nint array);

    [LibraryImport("oleaut32.dll")]
    private static partial int SafeArrayDestroy(nint array);
}

internal enum UiaEventKind
{
    Automation,
    PropertyChanged,
    StructureChanged,
    FocusChanged,
}

/// <summary>
/// One recorded event. <see cref="Id"/> is the event id, the property id or the structure change type;
/// <see cref="NewValue"/> is a property change's new value (a string, bool, int or double; null otherwise).
/// </summary>
internal sealed record UiaRecordedEvent(UiaEventKind Kind, int Id, UiaElement Sender, object? NewValue);

/// <summary>The events recorded since <see cref="UiaTestClient.RecordEvents"/>; disposing it removes the handlers.</summary>
internal sealed class UiaEventRecording : IDisposable
{
    readonly ConcurrentQueue<UiaRecordedEvent> _events = new();
    bool _disposed;

    internal Action? Unregister { get; set; }

    public IReadOnlyList<UiaRecordedEvent> Events => [.. _events];

    /// <summary>Waits until an event matching <paramref name="match"/> has been recorded; false on timeout.</summary>
    public bool WaitFor(Func<UiaRecordedEvent, bool> match, TimeSpan timeout) =>
        SpinWait.SpinUntil(() => _events.Any(match), timeout);

    internal void Add(UiaRecordedEvent recorded) => _events.Enqueue(recorded);

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Unregister?.Invoke();
    }
}

[GeneratedComClass]
internal sealed partial class AutomationEventSink(UiaTestClient client, UiaEventRecording recording) : IUIAutomationEventHandler
{
    public void HandleAutomationEvent(IUIAutomationElement sender, int eventId) =>
        recording.Add(new UiaRecordedEvent(UiaEventKind.Automation, eventId, new UiaElement(client, sender), null));
}

[GeneratedComClass]
internal sealed partial class PropertyChangedSink(UiaTestClient client, UiaEventRecording recording)
    : IUIAutomationPropertyChangedEventHandler
{
    // The caller owns a by-value VARIANT, so the value is read and never disposed here.
    public void HandlePropertyChangedEvent(IUIAutomationElement sender, int propertyId, ComVariant newValue) =>
        recording.Add(
            new UiaRecordedEvent(
                UiaEventKind.PropertyChanged,
                propertyId,
                new UiaElement(client, sender),
                newValue.VarType switch
                {
                    VarEnum.VT_BSTR => newValue.As<string>(),
                    VarEnum.VT_BOOL => newValue.As<bool>(),
                    VarEnum.VT_I4 => newValue.As<int>(),
                    VarEnum.VT_R8 => newValue.As<double>(),
                    _ => null,
                }
            )
        );
}

[GeneratedComClass]
internal sealed partial class FocusChangedSink(UiaTestClient client, UiaEventRecording recording)
    : IUIAutomationFocusChangedEventHandler
{
    public void HandleFocusChangedEvent(IUIAutomationElement sender) =>
        recording.Add(new UiaRecordedEvent(UiaEventKind.FocusChanged, 0, new UiaElement(client, sender), null));
}

[GeneratedComClass]
internal sealed partial class StructureChangedSink(UiaTestClient client, UiaEventRecording recording)
    : IUIAutomationStructureChangedEventHandler
{
    public void HandleStructureChangedEvent(IUIAutomationElement sender, int changeType, nint runtimeId) =>
        recording.Add(new UiaRecordedEvent(UiaEventKind.StructureChanged, changeType, new UiaElement(client, sender), null));
}

/// <summary>A bounding rectangle in physical screen pixels.</summary>
[StructLayout(LayoutKind.Sequential)]
internal readonly record struct UiaRect(int Left, int Top, int Right, int Bottom);

// The source generator treats a struct from another assembly as non-blittable unless runtime marshalling is disabled,
// so the client keeps its own copy of the VARIANT layout instead of the framework's ComVariantPassThrough.
[StructLayout(LayoutKind.Sequential)]
internal struct UiaVariant
{
    public ushort Vt;
    public ushort Reserved1;
    public ushort Reserved2;
    public ushort Reserved3;
    public nint Data1;
    public nint Data2;
}

[CustomMarshaller(typeof(ComVariant), MarshalMode.Default, typeof(UiaVariantMarshaller))]
internal static class UiaVariantMarshaller
{
    public static UiaVariant ConvertToUnmanaged(ComVariant managed) => Unsafe.BitCast<ComVariant, UiaVariant>(managed);

    public static ComVariant ConvertToManaged(UiaVariant unmanaged) => Unsafe.BitCast<UiaVariant, ComVariant>(unmanaged);
}

/// <summary>UI Automation ids the provider tests read (UIAutomationClient.h).</summary>
internal static class UiaIds
{
    public const int TreeScopeElement = 0x1;
    public const int TreeScopeChildren = 0x2;
    public const int TreeScopeDescendants = 0x4;
    public const int TreeScopeSubtree = 0x7;

    public const int InvokePattern = 10000;
    public const int SelectionPattern = 10001;
    public const int ValuePattern = 10002;
    public const int ScrollPattern = 10004;
    public const int ExpandCollapsePattern = 10005;
    public const int GridPattern = 10006;
    public const int WindowPattern = 10009;
    public const int GridItemPattern = 10007;
    public const int SelectionItemPattern = 10010;
    public const int TablePattern = 10012;
    public const int TableItemPattern = 10013;
    public const int TogglePattern = 10015;
    public const int ScrollItemPattern = 10017;

    public const int StructureChangedEvent = 20002;
    public const int MenuOpenedEvent = 20003;
    public const int AutomationFocusChangedEvent = 20005;
    public const int MenuClosedEvent = 20007;
    public const int InvokeInvokedEvent = 20009;
    public const int SelectionItemElementSelectedEvent = 20012;
    public const int WindowClosedEvent = 20017;

    public const int ControlTypeProperty = 30003;
    public const int NameProperty = 30005;
    public const int IsEnabledProperty = 30010;
    public const int AutomationIdProperty = 30011;
    public const int ValueValueProperty = 30045;
    public const int ExpandCollapseStateProperty = 30070;
    public const int SelectionItemIsSelectedProperty = 30079;
    public const int ToggleStateProperty = 30086;
}

// Slots a test never calls are declared without parameters only to keep the called methods at their vtable
// positions (UIAutomationClient.h order).
[GeneratedComInterface(StringMarshalling = StringMarshalling.Custom, StringMarshallingCustomType = typeof(BStrStringMarshaller))]
[Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee")]
internal partial interface IUIAutomation
{
    void CompareElements();
    void CompareRuntimeIds();
    void GetRootElement();
    IUIAutomationElement ElementFromHandle(nint hwnd);
    void ElementFromPoint();
    void GetFocusedElement();
    void GetRootElementBuildCache();
    void ElementFromHandleBuildCache();
    void ElementFromPointBuildCache();
    void GetFocusedElementBuildCache();
    void CreateTreeWalker();
    void get_ControlViewWalker();
    void get_ContentViewWalker();
    IUIAutomationTreeWalker get_RawViewWalker();
    void get_RawViewCondition();
    void get_ControlViewCondition();
    void get_ContentViewCondition();
    void CreateCacheRequest();
    IUIAutomationCondition CreateTrueCondition();
    void CreateFalseCondition();
    IUIAutomationCondition CreatePropertyCondition(int propertyId, [MarshalUsing(typeof(UiaVariantMarshaller))] ComVariant value);
    void CreatePropertyConditionEx();
    void CreateAndCondition();
    void CreateAndConditionFromArray();
    void CreateAndConditionFromNativeArray();
    void CreateOrCondition();
    void CreateOrConditionFromArray();
    void CreateOrConditionFromNativeArray();
    void CreateNotCondition();
    void AddAutomationEventHandler(
        int eventId,
        IUIAutomationElement element,
        int scope,
        nint cacheRequest,
        IUIAutomationEventHandler handler
    );
    void RemoveAutomationEventHandler(int eventId, IUIAutomationElement element, IUIAutomationEventHandler handler);
    unsafe void AddPropertyChangedEventHandlerNativeArray(
        IUIAutomationElement element,
        int scope,
        nint cacheRequest,
        IUIAutomationPropertyChangedEventHandler handler,
        int* propertyArray,
        int propertyCount
    );
    void AddPropertyChangedEventHandler();
    void RemovePropertyChangedEventHandler(IUIAutomationElement element, IUIAutomationPropertyChangedEventHandler handler);
    void AddStructureChangedEventHandler(
        IUIAutomationElement element,
        int scope,
        nint cacheRequest,
        IUIAutomationStructureChangedEventHandler handler
    );
    void RemoveStructureChangedEventHandler(IUIAutomationElement element, IUIAutomationStructureChangedEventHandler handler);
    void AddFocusChangedEventHandler(nint cacheRequest, IUIAutomationFocusChangedEventHandler handler);
    void RemoveFocusChangedEventHandler(IUIAutomationFocusChangedEventHandler handler);
    void RemoveAllEventHandlers();
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Custom, StringMarshallingCustomType = typeof(BStrStringMarshaller))]
[Guid("d22108aa-8ac5-49a5-837b-37bbb3d7591e")]
internal partial interface IUIAutomationElement
{
    void SetFocus();
    nint GetRuntimeId();
    IUIAutomationElement? FindFirst(int scope, IUIAutomationCondition condition);
    IUIAutomationElementArray? FindAll(int scope, IUIAutomationCondition condition);
    void FindFirstBuildCache();
    void FindAllBuildCache();
    void BuildUpdatedCache();
    void GetCurrentPropertyValue();
    void GetCurrentPropertyValueEx();
    void GetCachedPropertyValue();
    void GetCachedPropertyValueEx();
    nint GetCurrentPatternAs(int patternId, in Guid iid);
    void GetCachedPatternAs();
    nint GetCurrentPattern(int patternId);
    void GetCachedPattern();
    void GetCachedParent();
    void GetCachedChildren();
    int get_CurrentProcessId();
    int get_CurrentControlType();
    string? get_CurrentLocalizedControlType();
    string? get_CurrentName();
    void get_CurrentAcceleratorKey();
    void get_CurrentAccessKey();
    int get_CurrentHasKeyboardFocus();
    int get_CurrentIsKeyboardFocusable();
    int get_CurrentIsEnabled();
    string? get_CurrentAutomationId();
    string? get_CurrentClassName();
    string? get_CurrentHelpText();
    void get_CurrentCulture();
    int get_CurrentIsControlElement();
    int get_CurrentIsContentElement();
    int get_CurrentIsPassword();
    nint get_CurrentNativeWindowHandle();
    void get_CurrentItemType();
    int get_CurrentIsOffscreen();
    void get_CurrentOrientation();
    string? get_CurrentFrameworkId();
    void get_CurrentIsRequiredForForm();
    void get_CurrentItemStatus();
    UiaRect get_CurrentBoundingRectangle();
}

[GeneratedComInterface]
[Guid("14314595-b4bc-4055-95f2-58f2e42c9855")]
internal partial interface IUIAutomationElementArray
{
    int get_Length();
    IUIAutomationElement GetElement(int index);
}

[GeneratedComInterface]
[Guid("352ffba8-0973-437c-a61f-f64cafd81df9")]
internal partial interface IUIAutomationCondition;

[GeneratedComInterface]
[Guid("4042c624-389c-4afc-a630-9df854a541fc")]
internal partial interface IUIAutomationTreeWalker
{
    IUIAutomationElement? GetParentElement(IUIAutomationElement element);
    IUIAutomationElement? GetFirstChildElement(IUIAutomationElement element);
    IUIAutomationElement? GetLastChildElement(IUIAutomationElement element);
    IUIAutomationElement? GetNextSiblingElement(IUIAutomationElement element);
    IUIAutomationElement? GetPreviousSiblingElement(IUIAutomationElement element);
}

[GeneratedComInterface]
[Guid("fb377fbe-8ea6-46d5-9c73-6499642d3059")]
internal partial interface IUIAutomationInvokePattern
{
    void Invoke();
}

[GeneratedComInterface]
[Guid("94cf8058-9b8d-4ab9-8bfd-4cd0a33c8c70")]
internal partial interface IUIAutomationTogglePattern
{
    void Toggle();
    int get_CurrentToggleState();
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Custom, StringMarshallingCustomType = typeof(BStrStringMarshaller))]
[Guid("a94cd8b1-0844-4cd6-9d2d-640537ab39e9")]
internal partial interface IUIAutomationValuePattern
{
    void SetValue(string value);
    string? get_CurrentValue();
    int get_CurrentIsReadOnly();
}

[GeneratedComInterface]
[Guid("5ed5202e-b2ac-47a6-b638-4b0bf140d78e")]
internal partial interface IUIAutomationSelectionPattern
{
    IUIAutomationElementArray? GetCurrentSelection();
    int get_CurrentCanSelectMultiple();
    int get_CurrentIsSelectionRequired();
}

[GeneratedComInterface]
[Guid("a8efa66a-0fda-421a-9194-38021f3578ea")]
internal partial interface IUIAutomationSelectionItemPattern
{
    void Select();
    void AddToSelection();
    void RemoveFromSelection();
    int get_CurrentIsSelected();
    IUIAutomationElement? get_CurrentSelectionContainer();
}

[GeneratedComInterface]
[Guid("619be086-1f4e-4ee4-bafa-210128738730")]
internal partial interface IUIAutomationExpandCollapsePattern
{
    void Expand();
    void Collapse();
    int get_CurrentExpandCollapseState();
}

[GeneratedComInterface]
[Guid("88f4d42a-e881-459d-a77c-73bbbb7e02dc")]
internal partial interface IUIAutomationScrollPattern
{
    void Scroll(int horizontalAmount, int verticalAmount);
    void SetScrollPercent(double horizontalPercent, double verticalPercent);
    double get_CurrentHorizontalScrollPercent();
    double get_CurrentVerticalScrollPercent();
    double get_CurrentHorizontalViewSize();
    double get_CurrentVerticalViewSize();
    int get_CurrentHorizontallyScrollable();
    int get_CurrentVerticallyScrollable();
}

[GeneratedComInterface]
[Guid("414c3cdc-856b-4f5b-8538-3131c6302550")]
internal partial interface IUIAutomationGridPattern
{
    IUIAutomationElement GetItem(int row, int column);
    int get_CurrentRowCount();
    int get_CurrentColumnCount();
}

[GeneratedComInterface]
[Guid("620e691c-ea96-4710-a850-754b24ce2417")]
internal partial interface IUIAutomationTablePattern
{
    IUIAutomationElementArray? GetCurrentRowHeaders();
    IUIAutomationElementArray? GetCurrentColumnHeaders();
    int get_CurrentRowOrColumnMajor();
}

[GeneratedComInterface]
[Guid("b488300f-d015-4f19-9c29-bb595e3645ef")]
internal partial interface IUIAutomationScrollItemPattern
{
    void ScrollIntoView();
}

[GeneratedComInterface]
[Guid("78f8ef57-66c3-4e09-bd7c-e79b2004894d")]
internal partial interface IUIAutomationGridItemPattern
{
    IUIAutomationElement? get_CurrentContainingGrid();
    int get_CurrentRow();
    int get_CurrentColumn();
}

[GeneratedComInterface]
[Guid("0b964eb3-ef2e-4464-9c79-61d61737a27e")]
internal partial interface IUIAutomationTableItemPattern
{
    IUIAutomationElementArray? GetCurrentRowHeaderItems();
    IUIAutomationElementArray? GetCurrentColumnHeaderItems();
}

[GeneratedComInterface]
[Guid("146c3c17-f12e-4e22-8c27-f894b9b79c69")]
internal partial interface IUIAutomationEventHandler
{
    void HandleAutomationEvent(IUIAutomationElement sender, int eventId);
}

[GeneratedComInterface]
[Guid("40cd37d4-c756-4b0c-8c6f-bddfeeb13b50")]
internal partial interface IUIAutomationPropertyChangedEventHandler
{
    void HandlePropertyChangedEvent(
        IUIAutomationElement sender,
        int propertyId,
        [MarshalUsing(typeof(UiaVariantMarshaller))] ComVariant newValue
    );
}

[GeneratedComInterface]
[Guid("c270f6b5-5c69-4290-9745-7a7f97169468")]
internal partial interface IUIAutomationFocusChangedEventHandler
{
    void HandleFocusChangedEvent(IUIAutomationElement sender);
}

[GeneratedComInterface]
[Guid("0faef453-9208-43ef-bbb2-3b485177864f")]
internal partial interface IUIAutomationWindowPattern
{
    void Close();
    void WaitForInputIdle();
    void SetWindowVisualState();
    int get_CurrentCanMaximize();
    int get_CurrentCanMinimize();
    int get_CurrentIsModal();
}

[GeneratedComInterface]
[Guid("e81d1b4e-11c5-42f8-9754-e7036c79f054")]
internal partial interface IUIAutomationStructureChangedEventHandler
{
    void HandleStructureChangedEvent(IUIAutomationElement sender, int changeType, nint runtimeId);
}
