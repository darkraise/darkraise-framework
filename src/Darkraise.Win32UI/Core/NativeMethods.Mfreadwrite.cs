using System.Runtime.InteropServices;

namespace Darkraise.Win32UI.Core;

internal static partial class NativeMethods
{
    /// <summary>A synchronous <c>IMFSourceReader</c> over a byte stream; <paramref name="attributes"/> may be 0.</summary>
    [LibraryImport("mfreadwrite.dll")]
    internal static unsafe partial int MFCreateSourceReaderFromByteStream(nint byteStream, nint attributes, nint* reader);
}
