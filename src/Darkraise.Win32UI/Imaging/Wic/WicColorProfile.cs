using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Darkraise.Win32UI.Imaging;

// Reads the ICC profile a frame embeds (FR-COLR-02). Returns null for an untagged frame, which is
// the common case and not an error, and for a context that carries only an EXIF colour-space number
// rather than a profile.
internal static class WicColorProfile
{
    private static readonly StrategyBasedComWrappers ComWrappers = new();

    private const uint ContextProfile = 1; // WICColorContextProfile

    public static byte[]? TryRead(IWICBitmapFrameDecode frame, WicFactory factory, WicMetadataAllowance allowance)
    {
        try
        {
            return ReadCore(frame, factory, allowance);
        }
        catch (COMException)
        {
            return null; // a container that cannot report contexts is untagged as far as we care
        }
    }

    private static unsafe byte[]? ReadCore(IWICBitmapFrameDecode frame, WicFactory factory, WicMetadataAllowance allowance)
    {
        if (frame.GetColorContexts(0, null, out uint available) < 0 || available == 0)
        {
            return null;
        }

        // Only the first context is consulted: a frame with several carries alternates (for example a
        // CMYK companion), and picking anything but the first would silently retag the image.
        if (factory.Factory.CreateColorContext(out nint contextPtr) < 0 || contextPtr == 0)
        {
            return null;
        }

        try
        {
            nint one = contextPtr;
            if (frame.GetColorContexts(1, &one, out uint filled) < 0 || filled == 0)
            {
                return null;
            }

            var context = (IWICColorContext)
                ComWrappers.GetOrCreateObjectForComInstance(contextPtr, CreateObjectFlags.UniqueInstance);
            try
            {
                if (context.GetType(out uint kind) < 0 || kind != ContextProfile)
                {
                    return null; // an EXIF colour-space context has no profile bytes to read
                }

                if (context.GetProfileBytes(0, null, out uint size) < 0 || size == 0)
                {
                    return null;
                }

                byte[] profile = allowance.Allocate(size, "colour profile");
                fixed (byte* buffer = profile)
                {
                    if (context.GetProfileBytes(size, buffer, out uint written) < 0 || written == 0)
                    {
                        return null;
                    }
                }
                return profile;
            }
            finally
            {
                ((ComObject)(object)context).FinalRelease();
            }
        }
        finally
        {
            _ = Marshal.Release(contextPtr);
        }
    }
}
