using System.Runtime.InteropServices;

namespace Darkraise.Win32UI.Core;

internal static partial class NativeMethods
{
    /// <summary>The object id UI Automation sends in <c>WM_GETOBJECT</c> when it asks a window for its provider.</summary>
    internal const int UiaRootObjectId = -25;

    [LibraryImport("UIAutomationCore.dll")]
    internal static partial nint UiaReturnRawElementProvider(nint hwnd, nint wParam, nint lParam, nint provider);

    [LibraryImport("UIAutomationCore.dll")]
    internal static partial int UiaHostProviderFromHwnd(nint hwnd, out nint provider);

    [LibraryImport("UIAutomationCore.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool UiaClientsAreListening();

    [LibraryImport("UIAutomationCore.dll")]
    internal static partial int UiaRaiseAutomationEvent(nint provider, int eventId);

    [LibraryImport("UIAutomationCore.dll")]
    internal static partial int UiaRaiseAutomationPropertyChangedEvent(
        nint provider,
        int propertyId,
        VARIANT oldValue,
        VARIANT newValue
    );

    [LibraryImport("UIAutomationCore.dll")]
    internal static unsafe partial int UiaRaiseStructureChangedEvent(
        nint provider,
        int structureChangeType,
        int* runtimeId,
        int runtimeIdLength
    );

    [LibraryImport("UIAutomationCore.dll")]
    internal static partial int UiaRaiseNotificationEvent(
        nint provider,
        int notificationKind,
        int notificationProcessing,
        [MarshalAs(UnmanagedType.BStr)] string? displayString,
        [MarshalAs(UnmanagedType.BStr)] string? activityId
    );

    [LibraryImport("UIAutomationCore.dll")]
    internal static partial int UiaDisconnectProvider(nint provider);

    internal const ushort VT_I4 = 3;
    internal const ushort VT_UNKNOWN = 13;

    [LibraryImport("oleaut32.dll")]
    internal static partial nint SafeArrayCreateVector(ushort vt, int lowerBound, uint elements);

    [LibraryImport("oleaut32.dll")]
    internal static unsafe partial int SafeArrayAccessData(nint array, void** data);

    [LibraryImport("oleaut32.dll")]
    internal static partial int SafeArrayUnaccessData(nint array);
}
