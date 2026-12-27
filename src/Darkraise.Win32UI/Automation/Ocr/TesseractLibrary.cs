using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace Darkraise.Win32UI.Automation.Ocr;

/// <summary>
/// The C functions of an installed Tesseract (capi.h, 5.2 and later), called through pointers: the file has no fixed name,
/// and nothing links to it.
/// </summary>
internal sealed unsafe class TesseractLibrary
{
    private const int NeuralNetworkOnly = 1; // the one engine every kind of language file holds

    private static readonly Dictionary<string, TesseractLibrary> Loaded = new(StringComparer.OrdinalIgnoreCase);

    private readonly delegate* unmanaged[Cdecl]<nint> _create;
    private readonly delegate* unmanaged[Cdecl]<nint, void> _delete;
    private readonly delegate* unmanaged[Cdecl]<nint, byte*, int, byte*, int, byte**, int, byte**, byte**, nuint, int, int> _init;
    private readonly delegate* unmanaged[Cdecl]<nint, int, void> _setPageMode;
    private readonly delegate* unmanaged[Cdecl]<nint, byte*, int, int, int, int, void> _setImage;
    private readonly delegate* unmanaged[Cdecl]<nint, int, void> _setResolution;
    private readonly delegate* unmanaged[Cdecl]<nint, nint, int> _recognize;
    private readonly delegate* unmanaged[Cdecl]<nint, int, byte*> _getTable;
    private readonly delegate* unmanaged[Cdecl]<byte*, void> _deleteText;
    private readonly delegate* unmanaged[Cdecl]<nint, void> _clear;
    private readonly delegate* unmanaged[Cdecl]<nint> _createMonitor;
    private readonly delegate* unmanaged[Cdecl]<nint, void> _deleteMonitor;
    private readonly delegate* unmanaged[Cdecl]<nint, delegate* unmanaged[Cdecl]<void*, int, byte>, void> _setCancel;
    private readonly delegate* unmanaged[Cdecl]<nint, void*, void> _setCancelState;

    /// <summary>The functions <paramref name="find"/> finds by name; it answers 0 for one that is missing.</summary>
    /// <param name="path">The library's file, for the messages.</param>
    /// <param name="find">Finds a function by its name.</param>
    /// <exception cref="AutomationException">The library is not Tesseract, or an older one.</exception>
    public TesseractLibrary(string path, Func<string, nint> find)
    {
        var version = (delegate* unmanaged[Cdecl]<byte*>)find("TessVersion");
        if (version == null)
            throw new AutomationException($"{path} is not a Tesseract library.");
        Version = Marshal.PtrToStringUTF8((nint)version()) ?? "";

        _create = (delegate* unmanaged[Cdecl]<nint>)Get("TessBaseAPICreate");
        _delete = (delegate* unmanaged[Cdecl]<nint, void>)Get("TessBaseAPIDelete");
        _init = (delegate* unmanaged[Cdecl]<nint, byte*, int, byte*, int, byte**, int, byte**, byte**, nuint, int, int>)Get(
            "TessBaseAPIInit5"
        );
        _setPageMode = (delegate* unmanaged[Cdecl]<nint, int, void>)Get("TessBaseAPISetPageSegMode");
        _setImage = (delegate* unmanaged[Cdecl]<nint, byte*, int, int, int, int, void>)Get("TessBaseAPISetImage");
        _setResolution = (delegate* unmanaged[Cdecl]<nint, int, void>)Get("TessBaseAPISetSourceResolution");
        _recognize = (delegate* unmanaged[Cdecl]<nint, nint, int>)Get("TessBaseAPIRecognize");
        _getTable = (delegate* unmanaged[Cdecl]<nint, int, byte*>)Get("TessBaseAPIGetTsvText");
        _deleteText = (delegate* unmanaged[Cdecl]<byte*, void>)Get("TessDeleteText");
        _clear = (delegate* unmanaged[Cdecl]<nint, void>)Get("TessBaseAPIClear");
        _createMonitor = (delegate* unmanaged[Cdecl]<nint>)Get("TessMonitorCreate");
        _deleteMonitor = (delegate* unmanaged[Cdecl]<nint, void>)Get("TessMonitorDelete");
        _setCancel = (delegate* unmanaged[Cdecl]<nint, delegate* unmanaged[Cdecl]<void*, int, byte>, void>)Get(
            "TessMonitorSetCancelFunc"
        );
        _setCancelState = (delegate* unmanaged[Cdecl]<nint, void*, void>)Get("TessMonitorSetCancelThis");

        nint Get(string name) =>
            find(name) is var function and not 0
                ? function
                : throw new AutomationException(
                    $"Tesseract {Version} ({path}) is too old: it has no {name}. Version 5.2 or later is needed."
                );
    }

    public string Version { get; }

    /// <summary>The library in a file, which stays loaded for as long as the process runs.</summary>
    /// <param name="path">The file's full path; the libraries it needs are looked for beside it.</param>
    /// <exception cref="AutomationException">The file cannot be loaded, or is no Tesseract that will do.</exception>
    public static TesseractLibrary Load(string path)
    {
        lock (Loaded)
        {
            if (Loaded.TryGetValue(path, out var library))
                return library;

            nint handle;
            try
            {
                handle = NativeLibrary.Load(path);
            }
            catch (BadImageFormatException e)
            {
                throw new AutomationException(
                    $"{path} is no library for this kind of program ({RuntimeInformation.ProcessArchitecture}).",
                    e
                );
            }
            catch (DllNotFoundException e)
            {
                throw new AutomationException($"{path} cannot be loaded; a library it needs may be missing.", e);
            }

            library = new TesseractLibrary(path, name => NativeLibrary.TryGetExport(handle, name, out var address) ? address : 0);
            Loaded.Add(path, library);
            return library;
        }
    }

    /// <summary>A Tesseract that has read one language's data. It serves one thread at a time.</summary>
    internal sealed class Session : IDisposable
    {
        private readonly TesseractLibrary _library;
        private nint _api;

        /// <param name="library">The functions.</param>
        /// <param name="language">The language's name, such as <c>eng</c>.</param>
        /// <param name="dataFile">
        /// The language's data. It is read here, because Tesseract opens files by a name in the system's code page.
        /// </param>
        /// <exception cref="AutomationException">The data cannot be read, or Tesseract cannot use it.</exception>
        public Session(TesseractLibrary library, string language, string dataFile)
        {
            _library = library;
            byte[] data;
            try
            {
                data = File.ReadAllBytes(dataFile);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new AutomationException($"{dataFile} cannot be read: {e.Message}", e);
            }
            _api = library._create();
            int result;
            fixed (byte* bytes = data)
            fixed (byte* name = Encoding.UTF8.GetBytes(language + '\0'))
                result = library._init(_api, bytes, data.Length, name, NeuralNetworkOnly, null, 0, null, null, 0, 0);
            if (result != 0)
            {
                Dispose();
                throw new AutomationException($"Tesseract {library.Version} cannot use {dataFile}.");
            }
        }

        /// <summary>Reads a gray picture and answers with Tesseract's table of what it holds.</summary>
        /// <param name="gray">One byte for each pixel, row after row.</param>
        /// <param name="width">The picture's width.</param>
        /// <param name="height">The picture's height.</param>
        /// <param name="pageMode">How the text is laid out, a <c>TessPageSegMode</c>.</param>
        /// <param name="cancellationToken">Asked before each word.</param>
        /// <exception cref="AutomationException">Tesseract could not read the picture.</exception>
        public string Read(byte[] gray, int width, int height, int pageMode, CancellationToken cancellationToken)
        {
            var state = GCHandle.Alloc(cancellationToken);
            var monitor = _library._createMonitor();
            try
            {
                _library._setCancel(monitor, &IsCancelled);
                _library._setCancelState(monitor, (void*)GCHandle.ToIntPtr(state));
                _library._setPageMode(_api, pageMode);
                fixed (byte* pixels = gray)
                    _library._setImage(_api, pixels, width, height, 1, width);
                _library._setResolution(_api, 300);

                var result = _library._recognize(_api, monitor);
                // The words after the cancel are made up.
                cancellationToken.ThrowIfCancellationRequested();
                if (result != 0)
                    throw new AutomationException($"Tesseract {_library.Version} could not read the picture ({result}).");

                var table = _library._getTable(_api, 0);
                try
                {
                    return Marshal.PtrToStringUTF8((nint)table) ?? "";
                }
                finally
                {
                    _library._deleteText(table);
                }
            }
            finally
            {
                _library._clear(_api);
                _library._deleteMonitor(monitor);
                state.Free();
            }
        }

        public void Dispose()
        {
            if (_api != 0)
                _library._delete(_api);
            _api = 0;
        }

        [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
        private static byte IsCancelled(void* state, int words) =>
            ((CancellationToken)GCHandle.FromIntPtr((nint)state).Target!).IsCancellationRequested ? (byte)1 : (byte)0;
    }
}
