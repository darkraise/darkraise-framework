using Darkraise.Inference.Compute;

namespace Darkraise.Inference.Cpu;

/// <summary>Rows that live between runs, one after the other as F32 or F16.</summary>
internal sealed unsafe class CpuState(StateRequest request, CpuBackend backend) : IComputeState
{
    public StateRequest Request { get; } = request;

    internal NativeBlock Block { get; } = NativeBlock.Allocate(BytesOf(request), $"the state '{request.Name}'");

    /// <summary>Whether nobody may use the state any more; plans that already do keep its memory.</summary>
    internal bool IsDisposed { get; private set; }

    internal byte* Rows => Block.Pointer;

    internal long RowBytes => Request.Type.RowBytes(Request.Columns);

    internal static Int128 BytesOf(StateRequest request) => (Int128)request.Rows * request.Type.RowBytes(request.Columns);

    public void Dispose()
    {
        using (backend.Enter())
        {
            backend.Forget(this);
            Release();
        }
    }

    /// <summary>Gives the memory up; the caller holds the lock of the backend.</summary>
    internal void Release()
    {
        IsDisposed = true;
        Block.Dispose();
    }
}
