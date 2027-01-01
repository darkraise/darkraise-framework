using System.Runtime.InteropServices;
using Darkraise.IO;

namespace Darkraise.Inference.NGrams;

/// <summary>Zeroed memory outside the managed heap, which has no limit of 2 GiB for one table.</summary>
internal sealed unsafe class NgramMemory : SafeHandle
{
    internal NgramMemory(long bytes)
        : base(0, ownsHandle: true)
    {
        AllocationHook.Report(bytes);
        SetHandle((nint)NativeMemory.AllocZeroed((nuint)bytes));
    }

    public override bool IsInvalid => handle == 0;

    internal byte* Start => (byte*)handle;

    protected override bool ReleaseHandle()
    {
        NativeMemory.Free((void*)handle);
        return true;
    }
}
