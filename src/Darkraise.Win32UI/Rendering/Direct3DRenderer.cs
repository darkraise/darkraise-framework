using Darkraise.Imaging.Pixels;
using Darkraise.Models;
using Darkraise.Models.Rendering;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Rendering;

/// <summary>The device a <see cref="Direct3DRenderer"/> draws with.</summary>
internal enum Direct3DDriver
{
    /// <summary>The GPU.</summary>
    Hardware = 1,

    /// <summary>Windows' software rasteriser: no GPU needed, the same output on every machine; for tests.</summary>
    Warp = 5,
}

/// <summary>
/// Draws models with Direct3D 11 into an offscreen target read back into the caller's buffer, as the software renderer
/// draws them. Create it with <see cref="TryCreate()"/>; dispose it after the models it prepared.
/// </summary>
public sealed class Direct3DRenderer : IModelRenderer, IDisposable
{
    private const uint SdkVersion = 7;
    private const int FeatureLevel11 = 0xB000;

    private IntPtr _device;
    private IntPtr _context;

    private Direct3DRenderer(IntPtr device, IntPtr context)
    {
        _device = device;
        _context = context;
    }

    /// <summary>A renderer on the GPU, or null when no Direct3D 11 device can be created.</summary>
    public static Direct3DRenderer? TryCreate() => TryCreate(Direct3DDriver.Hardware);

    internal static Direct3DRenderer? TryCreate(Direct3DDriver driver)
    {
        if (!OperatingSystem.IsWindows())
            return null;

        int result;
        IntPtr device;
        IntPtr context;
        int level;
        try
        {
            result = NativeMethods.D3D11CreateDevice(
                IntPtr.Zero,
                (int)driver,
                IntPtr.Zero,
                0,
                IntPtr.Zero,
                0,
                SdkVersion,
                out device,
                out level,
                out context
            );
        }
        catch (DllNotFoundException)
        {
            return null;
        }

        if (result < 0)
            return null;
        if (level < FeatureLevel11)
        {
            Release(ref context);
            Release(ref device);
            return null;
        }

        return new Direct3DRenderer(device, context);
    }

    /// <inheritdoc/>
    public IPreparedModel Prepare(Model model, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(model);
        ObjectDisposedException.ThrowIf(_device == IntPtr.Zero, this);
        throw new NotImplementedException("The Direct3D 11 scene is not built yet.");
    }

    /// <inheritdoc/>
    public void Render(
        IPreparedModel model,
        ModelCamera camera,
        PixelBuffer target,
        RenderOptions options,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(options);
        ObjectDisposedException.ThrowIf(_device == IntPtr.Zero, this);
        throw new ArgumentException("The model was not prepared by this renderer.", nameof(model));
    }

    /// <summary>Releases the device.</summary>
    public void Dispose()
    {
        Release(ref _context);
        Release(ref _device);
    }

    private static void Release(ref IntPtr unknown)
    {
        if (unknown != IntPtr.Zero)
            System.Runtime.InteropServices.Marshal.Release(unknown);
        unknown = IntPtr.Zero;
    }
}
