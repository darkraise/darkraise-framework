using System.Numerics;
using System.Runtime.InteropServices;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Rendering;

namespace Darkraise.Win32UI.Automation.Screen;

/// <summary>
/// The Direct3D 11 device window captures draw into and are read back from. All captures of the process share one,
/// because a driver can start sixteen threads and take 26 MB for each.
/// </summary>
internal sealed unsafe class CaptureDevice
{
    const uint CreateDeviceBgraSupport = 0x20;
    const uint SdkVersion = 7;
    const int DxgiErrorUnsupported = unchecked((int)0x887A_0004);
    const uint Opaque = 0xFF00_0000;

    static readonly Guid IidDxgiDevice = new("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
    static readonly Guid IidDirect3DDevice = new("a37624ab-8d5f-4650-9d3e-9eae3d9bc670");
    static readonly Lock s_gate = new();
    static CaptureDevice? s_shared;

    nint _device;
    nint _context;
    nint _winRtDevice;
    int _users = 1;

    internal CaptureDevice(Direct3DDriver driver)
    {
        CaptureFailedException.ThrowIfFailed(
            NativeMethods.D3D11CreateDevice(
                0,
                (int)driver,
                0,
                CreateDeviceBgraSupport,
                0,
                0,
                SdkVersion,
                out _device,
                out _,
                out _context
            )
        );
        try
        {
            // The capture service and the threads of other captures use the same context.
            D3D11.ProtectFromThreads(_context);
            _winRtDevice = Wrap(_device);
        }
        catch
        {
            Destroy();
            throw;
        }
    }

    /// <summary>The <c>ID3D11Device</c>.</summary>
    public nint Direct3DDevice => _device;

    /// <summary>The device as the Windows Runtime takes it, an <c>IDirect3DDevice</c>; 0 once it is released.</summary>
    public nint WinRtDevice => _winRtDevice;

    /// <summary>Test seam: the device answers as if the driver had taken it away.</summary>
    internal bool LostForTest { get; set; }

    /// <summary>
    /// The shared device, made when nobody has one or the driver took it away; each call needs a <see cref="Release"/>.
    /// </summary>
    /// <exception cref="ExternalException">There is no Direct3D 11 device.</exception>
    public static CaptureDevice Acquire()
    {
        lock (s_gate)
        {
            if (s_shared is { } shared && !shared.LostForTest && !D3D11.IsRemoved(shared._device))
            {
                shared._users++;
                return shared;
            }
            return s_shared = Create();
        }
    }

    /// <summary>Gives the device back; the last user's call destroys it.</summary>
    public void Release()
    {
        lock (s_gate)
        {
            if (--_users > 0)
                return;
            if (s_shared == this)
                s_shared = null;
        }
        Destroy();
    }

    /// <summary>Copies the asked pixels out of a BGRA texture, opaque; where the crop has none the picture is black.</summary>
    public ImageData Read(nint texture, ClientCrop crop)
    {
        var pixels = new uint[crop.Width * crop.Height];
        var source = crop.Source;
        if ((source.Width, source.Height) != (crop.Width, crop.Height))
            Array.Fill(pixels, Opaque);
        if (!crop.HasPixels)
            return new ImageData(pixels, crop.Width, crop.Height);

        var staging = D3D11.CreateTexture2D(
            _device,
            new D3D11_TEXTURE2D_DESC
            {
                Width = (uint)source.Width,
                Height = (uint)source.Height,
                MipLevels = 1,
                ArraySize = 1,
                Format = D3D11.FormatB8G8R8A8Unorm,
                SampleCount = 1,
                Usage = D3D11.UsageStaging,
                CPUAccessFlags = D3D11.CpuAccessRead,
            },
            null
        );
        try
        {
            var box = new D3D11_BOX
            {
                Left = (uint)source.Left,
                Top = (uint)source.Top,
                Right = (uint)source.Right,
                Bottom = (uint)source.Bottom,
                Back = 1,
            };
            D3D11.CopySubresourceRegion(_context, staging, texture, box);
            var mapped = D3D11.Map(_context, staging, D3D11.MapRead);
            try
            {
                for (var y = 0; y < source.Height; y++)
                {
                    var row = new ReadOnlySpan<uint>((byte*)mapped.Data + ((long)y * mapped.RowPitch), source.Width);
                    CopyOpaque(row, pixels.AsSpan(((crop.Top + y) * crop.Width) + crop.Left, source.Width));
                }
            }
            finally
            {
                D3D11.Unmap(_context, staging);
            }
        }
        finally
        {
            Marshal.Release(staging);
        }
        return new ImageData(pixels, crop.Width, crop.Height);
    }

    // Windows 11 rounds a window's corners, which leaves see-through pixels in its picture. With vectors, because one by one
    // the pixels of a 4K window take 11 ms instead of 4.
    static void CopyOpaque(ReadOnlySpan<uint> source, Span<uint> destination)
    {
        var opaque = new Vector<uint>(Opaque);
        var x = 0;
        for (; x <= source.Length - Vector<uint>.Count; x += Vector<uint>.Count)
            (new Vector<uint>(source[x..]) | opaque).CopyTo(destination[x..]);
        for (; x < source.Length; x++)
            destination[x] = source[x] | Opaque;
    }

    static CaptureDevice Create()
    {
        try
        {
            return new CaptureDevice(Direct3DDriver.Hardware);
        }
        catch (CaptureFailedException exception) when (exception.ErrorCode == DxgiErrorUnsupported)
        {
            return new CaptureDevice(Direct3DDriver.Warp);
        }
    }

    static nint Wrap(nint device)
    {
        CaptureFailedException.ThrowIfFailed(Marshal.QueryInterface(device, in IidDxgiDevice, out var dxgiDevice));
        nint wrapped;
        var result = NativeMethods.CreateDirect3D11DeviceFromDXGIDevice(dxgiDevice, &wrapped);
        Marshal.Release(dxgiDevice);
        CaptureFailedException.ThrowIfFailed(result);
        result = Marshal.QueryInterface(wrapped, in IidDirect3DDevice, out var winRtDevice);
        Marshal.Release(wrapped);
        CaptureFailedException.ThrowIfFailed(result);
        return winRtDevice;
    }

    void Destroy()
    {
        D3D11.Release(ref _winRtDevice);
        D3D11.Release(ref _context);
        D3D11.Release(ref _device);
    }
}
