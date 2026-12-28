using System.Runtime.InteropServices;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Automation.Ocr;

/// <summary>
/// <c>Windows.Media.Ocr</c> through the vtables of its interfaces. Every pointer a method returns is the caller's to release.
/// </summary>
internal static unsafe class WindowsOcrInterop
{
    // Slots counted from windows.media.ocr.idl, windows.globalization.idl, windows.graphics.imaging.idl,
    // windows.security.cryptography.idl, windows.foundation.collections.h and AsyncInfo.idl of the Windows SDK 10.0.26100,
    // the three of IUnknown and the three of IInspectable included.
    private const int StaticsGetLanguages = 7;
    private const int StaticsFromLanguage = 9;
    private const int StaticsFromUserLanguages = 10;
    private const int EngineRecognizeAsync = 6;
    private const int EngineGetLanguage = 7;
    private const int ResultGetLines = 6;
    private const int ResultGetTextAngle = 7;
    private const int ReferenceGetValue = 6;
    private const int LineGetWords = 6;
    private const int WordGetRect = 6;
    private const int WordGetText = 7;
    private const int VectorGetAt = 6;
    private const int VectorGetSize = 7;
    private const int OperationGetResults = 8;
    private const int InfoGetStatus = 7;
    private const int InfoGetErrorCode = 8;
    private const int InfoCancel = 9;
    private const int InfoClose = 10;
    private const int LanguageFactoryCreate = 6;
    private const int LanguageGetTag = 6;
    private const int LanguageGetName = 7;
    private const int BufferFromBytes = 9;
    private const int BitmapFromBuffer = 9;

    private const int PixelFormatBgra8 = 87;
    private const int StatusStarted = 0;
    private const int StatusCompleted = 1;
    private const int InvalidArgument = unchecked((int)0x8007_0057);

    private static readonly Guid IidEngineStatics = new("5bffa85a-3384-3540-9940-699120d428a8");
    private static readonly Guid IidAsyncInfo = new("00000036-0000-0000-c000-000000000046");
    private static readonly Guid IidLanguageFactory = new("9b0252ac-0c27-44f8-b792-9793fb66c63e");
    private static readonly Guid IidBufferStatics = new("320b7e22-3cb0-4cdf-8663-1d28910065eb");
    private static readonly Guid IidBitmapStatics = new("df0385db-672f-4a9d-806e-c2442f343e86");

    // A thread without an apartment of its own needs the process's multithreaded one. Kept for good: initialising the
    // caller's thread instead would stop a UI thread from choosing its apartment later.
    private static readonly int Apartment = KeepApartment();

    /// <summary>A reference that is released at the end of its scope.</summary>
    internal readonly struct Reference(nint pointer) : IDisposable
    {
        public nint Pointer => pointer;

        public void Dispose()
        {
            if (pointer != 0)
                _ = Marshal.Release(pointer);
        }
    }

    /// <summary>A word with its rectangle in pixels of the bitmap.</summary>
    internal readonly record struct Word(string Text, float Left, float Top, float Width, float Height);

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowsRect
    {
        public float X;
        public float Y;
        public float Width;
        public float Height;
    }

    /// <summary>The languages Windows can read.</summary>
    public static List<OcrLanguage> GetLanguages()
    {
        using var statics = GetEngineStatics();
        using var languages = Get(statics.Pointer, StaticsGetLanguages, "list its languages");
        var result = new List<OcrLanguage>();
        for (uint i = 0, count = SizeOf(languages.Pointer); i < count; i++)
        {
            using var language = ItemAt(languages.Pointer, i);
            result.Add(new OcrLanguage(TextOf(language.Pointer, LanguageGetTag), TextOf(language.Pointer, LanguageGetName)));
        }
        return result;
    }

    /// <summary>An engine for a language, or the first of the user's Windows can read when null; 0 when it can read none.</summary>
    public static Reference CreateEngine(string? language)
    {
        using var statics = GetEngineStatics();
        if (language is null)
            return Get(statics.Pointer, StaticsFromUserLanguages, "start");

        using var languages = GetFactory("Windows.Globalization.Language", IidLanguageFactory);
        using var tag = new WindowsString(language);
        nint created;
        var result = ((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)Slot(languages.Pointer, LanguageFactoryCreate))(
            languages.Pointer,
            tag.Handle,
            &created
        );
        // No language has such a tag.
        if (result == InvalidArgument)
            return default;
        Check(result, "take the language");
        using var wanted = new Reference(created);

        nint engine;
        Check(
            ((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)Slot(statics.Pointer, StaticsFromLanguage))(
                statics.Pointer,
                wanted.Pointer,
                &engine
            ),
            "start"
        );
        return new Reference(engine);
    }

    /// <summary>The tag of the language an engine reads.</summary>
    public static string LanguageOf(Reference engine)
    {
        using var language = Get(engine.Pointer, EngineGetLanguage, "name its language");
        return TextOf(language.Pointer, LanguageGetTag);
    }

    /// <summary>A copy of pixels in 0xAARRGGBB as a <c>SoftwareBitmap</c>.</summary>
    public static Reference CreateBitmap(ReadOnlySpan<uint> pixels, int width, int height)
    {
        using var buffers = GetFactory("Windows.Security.Cryptography.CryptographicBuffer", IidBufferStatics);
        nint copy;
        fixed (uint* first = pixels)
        {
            Check(
                ((delegate* unmanaged[Stdcall]<nint, uint, byte*, nint*, int>)Slot(buffers.Pointer, BufferFromBytes))(
                    buffers.Pointer,
                    (uint)pixels.Length * sizeof(uint),
                    (byte*)first,
                    &copy
                ),
                "take the picture"
            );
        }
        using var buffer = new Reference(copy);

        using var bitmaps = GetFactory("Windows.Graphics.Imaging.SoftwareBitmap", IidBitmapStatics);
        nint bitmap;
        Check(
            ((delegate* unmanaged[Stdcall]<nint, nint, int, int, int, nint*, int>)Slot(bitmaps.Pointer, BitmapFromBuffer))(
                bitmaps.Pointer,
                buffer.Pointer,
                PixelFormatBgra8,
                width,
                height,
                &bitmap
            ),
            "take the picture"
        );
        return new Reference(bitmap);
    }

    /// <summary>One recognition under way; disposing it before it is done cancels it.</summary>
    internal sealed class Recognition : IDisposable
    {
        private nint _operation;
        private nint _info;

        public Recognition(Reference engine, Reference bitmap)
        {
            nint operation;
            Check(
                ((delegate* unmanaged[Stdcall]<nint, nint, nint*, int>)Slot(engine.Pointer, EngineRecognizeAsync))(
                    engine.Pointer,
                    bitmap.Pointer,
                    &operation
                ),
                "read the picture"
            );
            var result = Marshal.QueryInterface(operation, in IidAsyncInfo, out _info);
            if (result < 0)
            {
                _ = Marshal.Release(operation);
                Check(result, "follow the reading");
            }
            _operation = operation;
        }

        /// <exception cref="AutomationException">The recognition failed.</exception>
        public bool IsDone()
        {
            Check(GetStatus(out var status), "follow the reading");
            if (status is StatusStarted or StatusCompleted)
                return status == StatusCompleted;
            int code;
            Check(
                ((delegate* unmanaged[Stdcall]<nint, int*, int>)Slot(_info, InfoGetErrorCode))(_info, &code),
                "follow the reading"
            );
            throw new AutomationException($"Windows text recognition could not read the picture (0x{code:X8}).");
        }

        /// <summary>
        /// The lines of words, once it is done, and the angle in degrees Windows turned the bitmap by, around its centre and
        /// against the clock, before it placed the words.
        /// </summary>
        public (List<List<Word>> Lines, double Angle) GetLines()
        {
            using var result = Get(_operation, OperationGetResults, "hand over what it read");
            double angle = 0;
            using (var reference = Get(result.Pointer, ResultGetTextAngle, "tell the angle"))
            {
                if (reference.Pointer != 0)
                {
                    Check(
                        ((delegate* unmanaged[Stdcall]<nint, double*, int>)Slot(reference.Pointer, ReferenceGetValue))(
                            reference.Pointer,
                            &angle
                        ),
                        "tell the angle"
                    );
                }
            }
            using var lines = Get(result.Pointer, ResultGetLines, "list the lines");
            var read = new List<List<Word>>();
            for (uint i = 0, count = SizeOf(lines.Pointer); i < count; i++)
            {
                using var line = ItemAt(lines.Pointer, i);
                using var words = Get(line.Pointer, LineGetWords, "list the words");
                var texts = new List<Word>();
                for (uint j = 0, wordCount = SizeOf(words.Pointer); j < wordCount; j++)
                {
                    using var word = ItemAt(words.Pointer, j);
                    WindowsRect rect;
                    Check(
                        ((delegate* unmanaged[Stdcall]<nint, WindowsRect*, int>)Slot(word.Pointer, WordGetRect))(
                            word.Pointer,
                            &rect
                        ),
                        "place a word"
                    );
                    texts.Add(new Word(TextOf(word.Pointer, WordGetText), rect.X, rect.Y, rect.Width, rect.Height));
                }
                read.Add(texts);
            }
            return (read, angle);
        }

        public void Dispose()
        {
            if (_operation == 0)
                return;
            // A cancelled operation is let go as it is: Windows still reads the bitmap until its work would have ended.
            _ = GetStatus(out var status);
            var slot = status == StatusStarted ? InfoCancel : InfoClose;
            _ = ((delegate* unmanaged[Stdcall]<nint, int>)Slot(_info, slot))(_info);
            _ = Marshal.Release(_info);
            _ = Marshal.Release(_operation);
            (_operation, _info) = (0, 0);
        }

        private int GetStatus(out int status)
        {
            fixed (int* value = &status)
                return ((delegate* unmanaged[Stdcall]<nint, int*, int>)Slot(_info, InfoGetStatus))(_info, value);
        }
    }

    private static Reference GetEngineStatics() => GetFactory("Windows.Media.Ocr.OcrEngine", IidEngineStatics);

    private static Reference GetFactory(string runtimeClass, Guid iid)
    {
        Check(Apartment, "start");
        using var name = new WindowsString(runtimeClass);
        nint factory;
        var result = NativeMethods.RoGetActivationFactory(name.Handle, &iid, &factory);
        if (result < 0)
            throw new AutomationException($"This Windows has no text recognition ({runtimeClass}: 0x{result:X8}).");
        return new Reference(factory);
    }

    private static int KeepApartment()
    {
        nint cookie;
        return NativeMethods.CoIncrementMTAUsage(&cookie);
    }

    // A getter that answers with an interface.
    private static Reference Get(nint instance, int slot, string action)
    {
        nint value;
        Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(instance, slot))(instance, &value), action);
        return new Reference(value);
    }

    private static uint SizeOf(nint vector)
    {
        uint size;
        Check(((delegate* unmanaged[Stdcall]<nint, uint*, int>)Slot(vector, VectorGetSize))(vector, &size), "count what it read");
        return size;
    }

    private static Reference ItemAt(nint vector, uint index)
    {
        nint item;
        Check(
            ((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Slot(vector, VectorGetAt))(vector, index, &item),
            "hand over what it read"
        );
        return new Reference(item);
    }

    private static string TextOf(nint instance, int slot)
    {
        nint text;
        Check(((delegate* unmanaged[Stdcall]<nint, nint*, int>)Slot(instance, slot))(instance, &text), "hand over a text");
        using var owned = new WindowsString(text);
        return owned.ToString();
    }

    private static nint Slot(nint instance, int slot) => (*(nint**)instance)[slot];

    private static void Check(int result, string action)
    {
        if (result < 0)
            throw new AutomationException($"Windows text recognition could not {action} (0x{result:X8}).");
    }

    /// <summary>An <c>HSTRING</c> that is deleted at the end of its scope.</summary>
    private readonly struct WindowsString(nint handle) : IDisposable
    {
        public WindowsString(string text)
            : this(Create(text)) { }

        public nint Handle => handle;

        public override string ToString()
        {
            uint length;
            var characters = NativeMethods.WindowsGetStringRawBuffer(handle, &length);
            return new string(characters, 0, (int)length);
        }

        public void Dispose() => _ = NativeMethods.WindowsDeleteString(handle);

        private static nint Create(string text)
        {
            nint created;
            fixed (char* characters = text)
                Check(NativeMethods.WindowsCreateString(characters, (uint)text.Length, &created), "take a text");
            return created;
        }
    }
}
