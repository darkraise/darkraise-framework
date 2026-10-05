using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Darkraise.Imaging.Formats.Wic;

// One IWICImagingFactory per EngineRuntime (doc 10 §WIC interop), created via CoCreateInstance and wrapped
// with a UniqueInstance RCW (the FontCatalog idiom) so disposing one factory never invalidates another.
// COM is initialized multithreaded for the calling thread (engine MTA workers); a thread that already
// joined a different apartment (RPC_E_CHANGED_MODE) is left as-is — WIC works from any apartment.
public sealed class WicFactory : IDisposable
{
    private static readonly StrategyBasedComWrappers ComWrappers = new();
    private const int RpcEChangedMode = unchecked((int)0x80010106);

    internal IWICImagingFactory Factory { get; }

    public WicFactory()
    {
        int cohr = Wic.CoInitializeEx(0, Wic.CoinitMultithreaded);
        if (cohr < 0 && cohr != RpcEChangedMode)
        {
            Marshal.ThrowExceptionForHR(cohr);
        }

        int hr = Wic.CoCreateInstance(
            Wic.ClsidWicImagingFactory,
            0,
            Wic.ClsctxInprocServer,
            Wic.IidWicImagingFactory,
            out nint factoryPtr
        );
        Marshal.ThrowExceptionForHR(hr);

        Factory = (IWICImagingFactory)
            ComWrappers.GetOrCreateObjectForComInstance(
                factoryPtr,
                CreateObjectFlags.UniqueInstance
            );
        Marshal.Release(factoryPtr);
    }

    public void Dispose() => ((ComObject)(object)Factory).FinalRelease();
}
