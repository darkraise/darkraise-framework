using System.Runtime.InteropServices;

namespace Darkraise.Win32UI.Core;

internal static partial class NativeMethods
{
    /// <summary><c>MF_VERSION</c> of the Windows 7 and later SDK.</summary>
    internal const uint MfVersion = 0x0002_0070;

    /// <summary><c>MFSTARTUP_LITE</c>: no socket library.</summary>
    internal const uint MfStartupLite = 1;

    /// <summary>Starts Media Foundation; reference-counted, each success paired with <see cref="MFShutdown"/>.</summary>
    [LibraryImport("mfplat.dll")]
    internal static partial int MFStartup(uint version, uint flags);

    [LibraryImport("mfplat.dll")]
    internal static partial int MFShutdown();

    /// <summary>An <c>IMFByteStream</c> over an <c>IStream</c>, holding its own reference to it.</summary>
    [LibraryImport("mfplat.dll")]
    internal static unsafe partial int MFCreateMFByteStreamOnStream(nint stream, nint* byteStream);

    [LibraryImport("mfplat.dll")]
    internal static unsafe partial int MFCreateMediaType(nint* mediaType);
}
