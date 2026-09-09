namespace Darkraise.Win32UI.Graphics.Direct2D;

using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Darkraise.Win32UI.Core;

/// <summary>
/// Manages Direct2D and DirectWrite factory lifecycle.
/// Call Initialize() during app startup, Shutdown() on exit.
/// </summary>
internal static partial class D2DFactoryManager
{
    private static readonly StrategyBasedComWrappers s_comWrappers = new();

    private static ID2D1Factory? _d2dFactory;
    private static IDWriteFactory? _dwriteFactory;
    private static IntPtr _d2dFactoryPtr;
    private static IntPtr _dwriteFactoryPtr;

    public static ID2D1Factory D2DFactory =>
        _initialized
            ? _d2dFactory!
            : throw new InvalidOperationException("Direct2D not initialized. Call D2DFactoryManager.Initialize().");

    public static IDWriteFactory DWriteFactory
    {
        get
        {
            if (!_initialized)
                Initialize();
            return _dwriteFactory!;
        }
    }

    public static bool IsInitialized => _initialized;

    private static readonly object s_initLock = new();

    /// <summary>
    /// Set only once both factories exist, and read by every fast path above.
    /// <para>It exists because the obvious double-check — on <c>_d2dFactory</c> — is wrong:
    /// <see cref="InitializeCore"/> publishes that field FIRST and the DirectWrite factory second, so a
    /// thread asking for <see cref="DWriteFactory"/> in between found <c>_d2dFactory</c> already set,
    /// returned from <see cref="Initialize"/> without waiting, and dereferenced a null
    /// <c>_dwriteFactory</c>. Volatile for the release/acquire pair: the writes inside
    /// <see cref="InitializeCore"/> cannot be reordered past this one, so a thread that observes it
    /// true observes both factories too.</para>
    /// </summary>
    private static volatile bool _initialized;

    public static void Initialize()
    {
        if (_initialized)
            return;
        lock (s_initLock)
        {
            if (_initialized)
                return;

            try
            {
                InitializeCore();
            }
            catch
            {
                // A start that failed between the two factories must not leave half of them behind.
                Shutdown();
                throw;
            }
            _initialized = true;
        }
    }

    private static void InitializeCore()
    {
        // Create D2D1 factory — MultiThreaded is safe for a shared-static instance
        var d2dIid = typeof(ID2D1Factory).GUID;
        int hr = D2D1CreateFactory(D2D1_FACTORY_TYPE.MultiThreaded, in d2dIid, IntPtr.Zero, out _d2dFactoryPtr);
        Marshal.ThrowExceptionForHR(hr);
        _d2dFactory = (ID2D1Factory)
            s_comWrappers.GetOrCreateObjectForComInstance(_d2dFactoryPtr, CreateObjectFlags.UniqueInstance);

        // Create DirectWrite factory
        var dwriteIid = typeof(IDWriteFactory).GUID;
        hr = NativeMethods.DWriteCreateFactory((int)DWRITE_FACTORY_TYPE.Shared, in dwriteIid, out _dwriteFactoryPtr);
        Marshal.ThrowExceptionForHR(hr);
        _dwriteFactory = (IDWriteFactory)
            s_comWrappers.GetOrCreateObjectForComInstance(_dwriteFactoryPtr, CreateObjectFlags.UniqueInstance);
    }

    /// <summary>
    /// Get the native COM interface pointer for a [GeneratedComInterface] managed wrapper.
    /// Uses the same StrategyBasedComWrappers used to create the wrapper.
    /// Returns IntPtr.Zero if the object is not a COM wrapper.
    /// </summary>
    public static IntPtr GetComInterfaceForObject(object obj)
    {
        try
        {
            return s_comWrappers.GetOrCreateComInterfaceForObject(obj, CreateComInterfaceFlags.None);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
        {
            return IntPtr.Zero;
        }
    }

    public static void Shutdown()
    {
        lock (s_initLock)
        {
            // Cleared first, so nothing takes a fast path to a factory that is being torn down.
            _initialized = false;

            // Release via managed wrappers — they own the COM ref from CreateObjectFlags.UniqueInstance.
            // Do NOT also Marshal.Release the raw pointer; that would double-free.
            ComHelper.Release(ref _dwriteFactory);
            _dwriteFactoryPtr = IntPtr.Zero;

            ComHelper.Release(ref _d2dFactory);
            _d2dFactoryPtr = IntPtr.Zero;
        }
    }

    // ── P/Invoke declarations ──

    [LibraryImport("d2d1.dll")]
    internal static partial int D2D1CreateFactory(
        D2D1_FACTORY_TYPE factoryType,
        in Guid riid,
        IntPtr pFactoryOptions,
        out IntPtr ppFactory
    );
}
