using System.Runtime.InteropServices;
using Darkraise.IO;

namespace Darkraise.Inference.Cpu;

/// <summary>
/// Zeroed memory that starts at a multiple of 64 bytes. A plan that uses the memory of a weight or a state holds a reference,
/// so that disposing them early frees nothing under it.
/// </summary>
internal sealed unsafe class NativeBlock : SafeHandle
{
    private const int Alignment = 64;

    private NativeBlock(void* start, long length)
        : base(0, ownsHandle: true)
    {
        SetHandle((nint)start);
        Pointer = (byte*)(((nint)start + Alignment - 1) & -Alignment);
        Length = length;
    }

    public override bool IsInvalid => handle == 0;

    internal byte* Pointer { get; }

    internal long Length { get; }

    /// <exception cref="ComputeDeviceException">There is not so much memory.</exception>
    internal static NativeBlock Allocate(Int128 bytes, string purpose)
    {
        if (bytes <= nint.MaxValue - Alignment)
        {
            AllocationHook.Report((long)bytes);
            try
            {
                // Pages from the system are zeros already and cost nothing before they are used, as most rows of a cache never
                // are. Clearing aligned memory would touch them all.
                return new NativeBlock(NativeMemory.AllocZeroed((nuint)bytes + Alignment), (long)bytes);
            }
            catch (OutOfMemoryException e)
            {
                throw new ComputeDeviceException(Message(), e) { IsOutOfMemory = true };
            }
        }

        throw new ComputeDeviceException(Message()) { IsOutOfMemory = true };

        string Message() => $"There is no memory for {purpose}, which needs {bytes} bytes.";
    }

    protected override bool ReleaseHandle()
    {
        NativeMemory.Free((void*)handle);
        return true;
    }
}
