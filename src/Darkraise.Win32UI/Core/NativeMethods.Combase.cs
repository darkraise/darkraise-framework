using System.Runtime.InteropServices;

namespace Darkraise.Win32UI.Core;

// The Windows Runtime as plain C functions. A runtime class is activated by its name and called through the vtable slots
// of its interfaces, which needs no projection package and stays NativeAOT-safe. An empty string is the null HSTRING.
internal static partial class NativeMethods
{
    /// <summary><c>RO_INIT_MULTITHREADED</c> of roapi.h.</summary>
    internal const int RO_INIT_MULTITHREADED = 1;

    [LibraryImport("combase.dll")]
    internal static partial int RoInitialize(int initType);

    [LibraryImport("combase.dll")]
    internal static partial void RoUninitialize();

    /// <summary>
    /// Keeps the process's multithreaded apartment alive, which every thread that initialised no apartment belongs to.
    /// </summary>
    [LibraryImport("combase.dll")]
    internal static unsafe partial int CoIncrementMTAUsage(nint* cookie);

    [LibraryImport("combase.dll")]
    internal static unsafe partial int RoGetActivationFactory(nint activatableClassId, Guid* iid, nint* factory);

    [LibraryImport("combase.dll")]
    internal static unsafe partial int WindowsCreateString(char* sourceString, uint length, nint* text);

    [LibraryImport("combase.dll")]
    internal static partial int WindowsDeleteString(nint text);

    /// <summary>The characters of <paramref name="text"/>, owned by it; <paramref name="length"/> may be null.</summary>
    [LibraryImport("combase.dll")]
    internal static unsafe partial char* WindowsGetStringRawBuffer(nint text, uint* length);
}
