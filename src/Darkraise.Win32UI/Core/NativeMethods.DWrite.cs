using System.Runtime.InteropServices;

namespace Darkraise.Win32UI.Core;

internal static partial class NativeMethods
{
    // Declared here rather than on D2DFactoryManager: the imaging backend creates its own factories on worker
    // threads and must not run that class's static initialiser or touch its shared COM state.
    [LibraryImport("dwrite.dll")]
    internal static partial int DWriteCreateFactory(int factoryType, in Guid iid, out nint factory);
}
