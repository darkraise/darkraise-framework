using System.Runtime.InteropServices;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Rendering;

namespace Darkraise.Win32UI.Automation.Screen;

/// <summary>
/// Windows Graphics Capture through raw vtable calls, which needs no projection package and stays NativeAOT-safe. Its
/// objects may be used on any thread of the multithreaded apartment, which .NET's threads are in. Who gets a pointer from
/// here releases it. A call that fails throws <see cref="CaptureFailedException"/>.
/// </summary>
internal static unsafe class GraphicsCaptureInterop
{
    // Slots counted from windows.graphics.capture.h, windows.graphics.capture.interop.h, windows.foundation.h and
    // windows.graphics.directx.direct3d11.interop.h of the Windows SDK 10.0.26100. A Windows Runtime interface starts with
    // the six of IInspectable, IGraphicsCaptureItemInterop and IDirect3DDxgiInterfaceAccess with the three of IUnknown.
    private const int ItemInteropCreateForWindow = 3;
    private const int PoolStaticsCreateFreeThreaded = 6;
    private const int PoolTryGetNextFrame = 7;
    private const int PoolCreateCaptureSession = 10;
    private const int SessionStartCapture = 6;
    private const int Session2SetIsCursorCaptureEnabled = 7;
    private const int Session3SetIsBorderRequired = 7;
    private const int FrameGetSurface = 6;
    private const int FrameGetContentSize = 8;
    private const int SurfaceAccessGetInterface = 3;
    private const int ClosableClose = 6;

    private static readonly Guid IidItemInterop = new("3628e81b-3cac-4c60-b7f4-23ce0e0c3356");
    private static readonly Guid IidItem = new("79c3f95b-31f7-4ec2-a464-632ef5d30760");
    private static readonly Guid IidPoolStatics2 = new("589b103f-6bbc-5df5-a991-02e28b3b66d5");
    private static readonly Guid IidSession2 = new("2c39ae40-7d2e-5044-804e-8b6799d4cf9e");
    private static readonly Guid IidSession3 = new("f2cdd966-22ae-5ea1-9596-3a289344c3be");
    private static readonly Guid IidSurfaceAccess = new("a9b3d012-3df2-4ee3-b8d1-8695f457d3c1");
    private static readonly Guid IidTexture2D = new("6f15aaf2-d208-4e89-9ab4-489535d34f9c");
    private static readonly Guid IidClosable = new("30d5a829-7fa4-4026-83bb-d75bae4ea99e");

    /// <summary>The capture item of a visible top-level window.</summary>
    public static nint CreateItem(nint window)
    {
        var factory = GetFactory("Windows.Graphics.Capture.GraphicsCaptureItem", IidItemInterop);
        nint item;
        int result;
        fixed (Guid* iid = &IidItem)
            result = ((delegate* unmanaged[Stdcall]<nint, nint, Guid*, nint*, int>)Slot(factory, ItemInteropCreateForWindow))(
                factory,
                window,
                iid,
                &item
            );
        Marshal.Release(factory);
        CaptureFailedException.ThrowIfFailed(result);
        return item;
    }

    /// <summary>A pool whose frames are taken with <see cref="TryGetNextFrame"/> from any thread.</summary>
    /// <param name="device">An <c>IDirect3DDevice</c>.</param>
    /// <param name="buffers">How many frames there can be at a time, those taken and not closed included.</param>
    /// <param name="size">The size of every frame's texture; a smaller window lies in its upper left corner.</param>
    public static nint CreateFramePool(nint device, int buffers, SIZE size)
    {
        var factory = GetFactory("Windows.Graphics.Capture.Direct3D11CaptureFramePool", IidPoolStatics2);
        nint pool;
        var result = (
            (delegate* unmanaged[Stdcall]<nint, nint, int, int, SIZE, nint*, int>)Slot(factory, PoolStaticsCreateFreeThreaded)
        )(factory, device, (int)D3D11.FormatB8G8R8A8Unorm, buffers, size, &pool);
        Marshal.Release(factory);
        Check(result);
        return pool;
    }

    /// <summary>A session that has not started.</summary>
    public static nint CreateSession(nint pool, nint item)
    {
        nint session;
        Check(((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)Slot(pool, PoolCreateCaptureSession))(pool, item, &session));
        return session;
    }

    /// <summary>Keeps the mouse pointer out of the pictures; Windows 10 before version 2004 always draws it.</summary>
    public static void HideCursor(nint session) => TurnOff(session, IidSession2, Session2SetIsCursorCaptureEnabled);

    /// <summary>
    /// Keeps the yellow border away that Windows draws around a captured window; Windows 10 always draws it. A program is meant
    /// to ask the user first, but nothing comes of asking: Windows 11 heeds the setting without.
    /// </summary>
    public static void HideBorder(nint session) => TurnOff(session, IidSession3, Session3SetIsBorderRequired);

    public static void Start(nint session) =>
        Check(((delegate* unmanaged[Stdcall]<nint, int>)Slot(session, SessionStartCapture))(session));

    /// <summary>The oldest frame nobody took, or 0 when there is none.</summary>
    public static nint TryGetNextFrame(nint pool)
    {
        nint frame;
        Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(pool, PoolTryGetNextFrame))(pool, &frame));
        return frame;
    }

    /// <summary>The size the window had when the frame was made, whether or not the texture has room for it.</summary>
    public static SIZE GetContentSize(nint frame)
    {
        SIZE size;
        Check(((delegate* unmanaged[Stdcall]<nint, SIZE*, int>)Slot(frame, FrameGetContentSize))(frame, &size));
        return size;
    }

    /// <summary>The frame's picture as an <c>ID3D11Texture2D</c>, valid until the frame is closed.</summary>
    public static nint GetTexture(nint frame)
    {
        nint surface;
        Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(frame, FrameGetSurface))(frame, &surface));
        var result = Marshal.QueryInterface(surface, in IidSurfaceAccess, out var access);
        Marshal.Release(surface);
        Check(result);
        nint texture;
        fixed (Guid* iid = &IidTexture2D)
            result = ((delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)Slot(access, SurfaceAccessGetInterface))(
                access,
                iid,
                &texture
            );
        Marshal.Release(access);
        Check(result);
        return texture;
    }

    /// <summary>Ends a frame, session or pool and releases it. It never throws: there is nothing to do about a failure.</summary>
    public static void Close(ref nint closable)
    {
        if (closable == 0)
            return;
        if (Marshal.QueryInterface(closable, in IidClosable, out var close) >= 0)
        {
            _ = ((delegate* unmanaged[Stdcall]<nint, int>)Slot(close, ClosableClose))(close);
            Marshal.Release(close);
        }
        Marshal.Release(closable);
        closable = 0;
    }

    private static nint Slot(nint instance, int slot) => (*(nint**)instance)[slot];

    private static void Check(int result) => CaptureFailedException.ThrowIfFailed(result);

    private static void TurnOff(nint session, Guid iid, int setter)
    {
        if (Marshal.QueryInterface(session, in iid, out var options) < 0)
            return;
        _ = ((delegate* unmanaged[Stdcall]<nint, byte, int>)Slot(options, setter))(options, 0);
        Marshal.Release(options);
    }

    private static nint GetFactory(string runtimeClass, Guid iid)
    {
        nint name;
        fixed (char* characters = runtimeClass)
            Check(NativeMethods.WindowsCreateString(characters, (uint)runtimeClass.Length, &name));
        nint factory;
        var result = NativeMethods.RoGetActivationFactory(name, &iid, &factory);
        _ = NativeMethods.WindowsDeleteString(name);
        Check(result);
        return factory;
    }
}
