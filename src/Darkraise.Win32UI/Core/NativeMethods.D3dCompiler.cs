using System.Runtime.InteropServices;

namespace Darkraise.Win32UI.Core;

internal static partial class NativeMethods
{
    // HLSL compiler — the Direct3D model renderer's shaders, compiled when the renderer is created

    [LibraryImport("d3dcompiler_47.dll")]
    internal static unsafe partial int D3DCompile(
        byte* sourceData,
        nuint sourceDataSize,
        byte* sourceName,
        IntPtr defines,
        IntPtr include,
        byte* entryPoint,
        byte* target,
        uint flags1,
        uint flags2,
        out IntPtr code,
        out IntPtr errorMessages
    );
}
