using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Darkraise.Win32UI.Automation;
using Darkraise.Win32UI.Automation.Ocr;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;
using Microsoft.Win32;

namespace Darkraise.Win32UI.Tests.Automation.Ocr;

// A stand-in for the native library: functions of this class behind the names Tesseract exports.
public sealed unsafe class TesseractOcrEngineTests : IDisposable
{
    private const string Header =
        "level\tpage_num\tblock_num\tpar_num\tline_num\tword_num\tleft\ttop\twidth\theight\tconf\ttext\n";

    private static readonly List<string> Calls = [];
    private static readonly HashSet<nint> Texts = [];
    private static readonly ManualResetEventSlim Entered = new();
    private static readonly ManualResetEventSlim MayGoOn = new(true);
    private static string s_table = "";
    private static int s_initResult;
    private static int s_recognizeResult;
    private static byte[] s_picture = [];
    private static (int Width, int Height, int BytesPerPixel, int Stride) s_layout;
    private static delegate* unmanaged[Cdecl]<void*, int, byte> s_isCancelled;
    private static void* s_cancelState;

    private readonly string _folder = Directory.CreateTempSubdirectory("ocr-tesseract-").FullName;

    public TesseractOcrEngineTests()
    {
        lock (Calls)
            Calls.Clear();
        Texts.Clear();
        Entered.Reset();
        MayGoOn.Set();
        (s_table, s_initResult, s_recognizeResult) = (Header, 0, 0);
        File.WriteAllText(Path.Combine(_folder, "libtesseract-5.dll"), "a stand-in");
        Directory.CreateDirectory(Path.Combine(_folder, "tessdata"));
        foreach (var language in new[] { "eng", "jpn", "osd" })
            File.WriteAllText(Path.Combine(_folder, "tessdata", language + ".traineddata"), "data of " + language);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static ImageData Picture => new([.. Enumerable.Repeat(0xFFFF0000u, 100 * 60)], 100, 60);

    public void Dispose()
    {
        MayGoOn.Set();
        Directory.Delete(_folder, recursive: true);
    }

    private TesseractOcrEngine Engine(string language = "eng", params string[] missing) =>
        new(language, _folder, path => new TesseractLibrary(path, name => missing.Contains(name) ? 0 : Find(name)));

    private static string[] CallsSoFar()
    {
        lock (Calls)
            return [.. Calls];
    }

    private static string Word(string at, int left, int top, int width, int height, string text) =>
        $"5\t1\t{at}\t{left}\t{top}\t{width}\t{height}\t91.5\t{text}\n";

    [Fact]
    public void Recognize_ReadsTheTableOfWords()
    {
        s_table =
            Header
            + "4\t1\t1\t1\t1\t0\t10\t10\t90\t20\t-1\t\n"
            + Word("1\t1\t1\t1", 10, 10, 40, 20, "Crédits")
            + Word("1\t1\t1\t2", 60, 10, 40, 20, "Center")
            + Word("1\t1\t2\t1", 10, 50, 41, 20, "Log-In")
            + Word("2\t1\t1\t1", 10, 90, 20, 21, " ")
            + Word("2\t1\t1\t2", 30, 90, 20, 21, "0K");
        using var engine = Engine();

        var words = engine.Recognize(Picture, 2, Token);

        Assert.Equal("Crédits Center\r\nLog-In\r\n0K", OcrResult.FromWords(words)?.Text);
        // Without the margin of 10 and at half the size, rounded outward.
        Assert.Equal([new(0, 0, 20, 10), new(25, 0, 45, 10), new(0, 20, 21, 30), new(10, 40, 20, 51)], words.Select(w => w.Rect));
        Assert.All(words, w => Assert.Equal(2, w.Scale));
        Assert.Equal(
            new AutoRect(0, 20, 21, 30),
            OcrFinder.Find(Picture, "Log-In 0K", engine, 2, cancellationToken: Token)?.Rect
        );
        Assert.Empty(Texts);
    }

    [Fact]
    public void Recognize_ALanguageWithoutSpaces_GetsNone()
    {
        s_table = Header + Word("1\t1\t1\t1", 10, 10, 40, 20, "a") + Word("1\t1\t1\t2", 60, 10, 40, 20, "b");
        using var engine = Engine("jpn");
        Assert.Equal("ab", OcrResult.FromWords(engine.Recognize(Picture, 1, Token))?.Text);
    }

    [Fact]
    public void Recognize_GivesTesseractAGrayPictureWithAMargin()
    {
        using var engine = Engine();
        engine.Recognize(Picture, 0, Token);

        Assert.Equal((320, 200, 1, 320), s_layout);
        // Pure red, the margin included.
        Assert.All(s_picture, p => Assert.Equal(76, p));
        Assert.Contains("image", CallsSoFar());
        Assert.Contains("resolution 300", CallsSoFar());
        Assert.Contains("mode 11", CallsSoFar());

        engine.Recognize(new ImageData(new uint[200 * 30], 200, 30), 0, Token);
        Assert.Contains("mode 7", CallsSoFar());
    }

    [Fact]
    public void Recognize_LoadsTheLanguageOnceAndGivesEverythingBack()
    {
        using (var engine = Engine())
        {
            engine.Recognize(Picture, 1, Token);
            engine.Recognize(Picture, 1, Token);
        }
        Assert.Equal(
            [
                "create",
                "init eng 'data of eng' 1",
                .. Enumerable
                    .Repeat<string[]>(
                        ["monitor", "mode 11", "image", "resolution 300", "recognize", "table", "clear", "monitor gone"],
                        2
                    )
                    .SelectMany(c => c),
                "delete",
            ],
            CallsSoFar()
        );
        Assert.Empty(Texts);
    }

    [Fact]
    public void Recognize_AfterDispose_IsRefused()
    {
        var engine = Engine();
        engine.Dispose();
        engine.Dispose();
        Assert.Throws<ObjectDisposedException>(() => engine.Recognize(Picture, 1, Token));
        Assert.Empty(CallsSoFar());
    }

    [Fact]
    public void Recognize_Cancelled_ReturnsAtOnceAndTheNextCallWorks()
    {
        s_table = Header + Word("1\t1\t1\t1", 10, 10, 40, 20, "Skip");
        using var engine = Engine();
        for (var i = 0; i < 20; i++)
        {
            MayGoOn.Reset();
            Entered.Reset();
            using var source = new CancellationTokenSource();
            var call = Task.Run(() => engine.Recognize(Picture, 1, source.Token), Token);
            Assert.True(Entered.Wait(TimeSpan.FromSeconds(10), Token));
            var watch = Stopwatch.StartNew();
            source.Cancel();
            Assert.ThrowsAny<OperationCanceledException>(() => call.GetAwaiter().GetResult());
            // Tesseract is still inside its own code; the caller is not.
            Assert.InRange(watch.ElapsedMilliseconds, 0, 2000);
            Assert.Equal(1, s_isCancelled(s_cancelState, 3));

            using var waiting = new CancellationTokenSource(20);
            Assert.ThrowsAny<OperationCanceledException>(() => engine.Recognize(Picture, 1, waiting.Token));

            MayGoOn.Set();
            Assert.Equal(["Skip"], engine.Recognize(Picture, 1, Token).Select(w => w.Text));
        }
        Assert.Empty(Texts);
    }

    // A host that logs TaskScheduler.UnobservedTaskException, as many do, would report each cancelled reading as an error.
    [Fact]
    public void Recognize_Cancelled_LeavesNoUnobservedFailure()
    {
        using var source = new CancellationTokenSource();
        var token = source.Token;
        var unobserved = 0;
        EventHandler<UnobservedTaskExceptionEventArgs> count = (_, e) =>
        {
            if (e.Exception.InnerException is OperationCanceledException cancelled && cancelled.CancellationToken == token)
                Interlocked.Increment(ref unobserved);
        };
        TaskScheduler.UnobservedTaskException += count;
        try
        {
            using var engine = Engine();
            CancelOne(engine);
            MayGoOn.Set();
            engine.Recognize(Picture, 1, Token);
            for (var i = 0; i < 10; i++)
            {
                Thread.Sleep(20);
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }
        }
        finally
        {
            TaskScheduler.UnobservedTaskException -= count;
        }
        Assert.Equal(0, unobserved);

        // On its own, because the call leads to the reading for as long as it is in scope.
        [MethodImpl(MethodImplOptions.NoInlining)]
        void CancelOne(TesseractOcrEngine engine)
        {
            MayGoOn.Reset();
            var call = Task.Run(() => engine.Recognize(Picture, 1, token), Token);
            Assert.True(Entered.Wait(TimeSpan.FromSeconds(10), Token));
            source.Cancel();
            Assert.ThrowsAny<OperationCanceledException>(() => call.GetAwaiter().GetResult());
        }
    }

    [Fact]
    public void Dispose_WhileTesseractStillReads_WaitsForItAside()
    {
        var engine = Engine();
        MayGoOn.Reset();
        using var source = new CancellationTokenSource();
        var call = Task.Run(() => engine.Recognize(Picture, 1, source.Token), Token);
        Assert.True(Entered.Wait(TimeSpan.FromSeconds(10), Token));
        source.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => call.GetAwaiter().GetResult());

        engine.Dispose();
        Assert.DoesNotContain("delete", CallsSoFar());
        MayGoOn.Set();
        Assert.True(SpinWait.SpinUntil(() => CallsSoFar().Contains("delete"), TimeSpan.FromSeconds(10)));
        Assert.Equal(["clear", "monitor gone", "delete"], CallsSoFar()[^3..]);
    }

    [Fact]
    public void WhatTesseractRefuses_IsReportedAndCleanedUp()
    {
        using (var engine = Engine())
        {
            s_initResult = -1;
            var refused = Assert.Throws<AutomationException>(() => engine.Recognize(Picture, 1, Token));
            Assert.Contains("eng.traineddata", refused.Message, StringComparison.Ordinal);
            Assert.Equal("delete", CallsSoFar()[^1]);

            (s_initResult, s_recognizeResult) = (0, -1);
            Assert.Throws<AutomationException>(() => engine.Recognize(Picture, 1, Token));
            Assert.Equal(["clear", "monitor gone"], CallsSoFar()[^2..]);

            s_recognizeResult = 0;
            Assert.Empty(engine.Recognize(Picture, 1, Token));
        }
        Assert.Throws<AutomationException>(() => Engine().Recognize(ImageData.Empty, 1, Token));
        Assert.Throws<ArgumentOutOfRangeException>(() => Engine().Recognize(Picture, -1, Token));
    }

    [Fact]
    public void ALanguageFileThatCannotBeRead_IsReportedByName_AndReadOnceItCan()
    {
        using var engine = Engine();
        var file = Path.Combine(_folder, "tessdata", "eng.traineddata");
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var error = Assert.Throws<AutomationException>(() => engine.Recognize(Picture, 1, Token));
            Assert.StartsWith(file + " cannot be read", error.Message, StringComparison.Ordinal);
            Assert.IsType<IOException>(error.InnerException);
        }
        Assert.Empty(CallsSoFar());

        Assert.Empty(engine.Recognize(Picture, 1, Token));
    }

    [Theory]
    [InlineData("vie")]
    [InlineData("eng+jpn")]
    [InlineData(@"..\tessdata\eng")]
    public void ALanguageWithoutData_IsRefusedWithTheOnesThereAre(string language)
    {
        using var engine = Engine(language);
        var error = Assert.Throws<AutomationException>(() => engine.Recognize(Picture, 1, Token));
        Assert.Contains($"no data for '{language}'. Installed: eng, jpn.", error.Message, StringComparison.Ordinal);
        Assert.Contains(_folder, error.Message, StringComparison.Ordinal);
        Assert.Equal(["eng", "jpn"], TesseractOcrEngine.GetInstalledLanguages(_folder));
    }

    [Fact]
    public void AnOldVersion_IsRefusedByName()
    {
        using var engine = Engine("eng", "TessBaseAPIInit5");
        var error = Assert.Throws<AutomationException>(() => engine.Recognize(Picture, 1, Token));
        Assert.Contains("Tesseract 5.5.1-standin", error.Message, StringComparison.Ordinal);
        Assert.Contains("too old", error.Message, StringComparison.Ordinal);
        Assert.Contains("5.2", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AFolderWithoutTesseract_IsRefusedWithWhereToGetIt()
    {
        var empty = Path.Combine(_folder, "tessdata");
        using var engine = new TesseractOcrEngine("eng", empty);
        var error = Assert.Throws<AutomationException>(() => engine.Recognize(Picture, 1, Token));
        Assert.Contains($"not installed in {empty}", error.Message, StringComparison.Ordinal);
        Assert.Contains("winget install", error.Message, StringComparison.Ordinal);

        error = Assert.Throws<AutomationException>(() => TesseractOcrEngine.GetInstalledLanguages("Tesseract-OCR"));
        Assert.Contains("full path", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AFileThatIsNoTesseract_IsRefused()
    {
        using var engine = new TesseractOcrEngine("eng", _folder);
        var library = Path.Combine(_folder, "libtesseract-5.dll");
        var error = Assert.Throws<AutomationException>(() => engine.Recognize(Picture, 1, Token));
        Assert.Contains(library + " is no library", error.Message, StringComparison.Ordinal);

        // Any library of Windows, under Tesseract's name. It stays loaded, so it lies where Dispose does not delete it.
        var other = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "darkraise-not-tesseract")).FullName;
        var copy = Path.Combine(other, "tesseract99.dll");
        if (!File.Exists(copy))
            File.Copy(Path.Combine(Environment.SystemDirectory, "version.dll"), copy);
        Directory.CreateDirectory(Path.Combine(other, "tessdata"));
        File.WriteAllText(Path.Combine(other, "tessdata", "eng.traineddata"), "");
        using var wrong = new TesseractOcrEngine("eng", other);
        error = Assert.Throws<AutomationException>(() => wrong.Recognize(Picture, 1, Token));
        Assert.Contains("tesseract99.dll is not a Tesseract library", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Installation_TakesTheInstallersNameAndTheNewestLibrary()
    {
        File.WriteAllText(Path.Combine(_folder, "tesseract99.dll"), "");
        File.WriteAllText(Path.Combine(_folder, "libtesseract-6.dll"), "");
        var missing = Path.Combine(_folder, "nowhere");
        var found = TesseractInstallation.FindIn([missing, _folder]);
        Assert.Equal((_folder, Path.Combine(_folder, "libtesseract-6.dll")), (found.Folder, found.LibraryFile));
        Assert.Contains(
            $"{missing} or {Path.Combine(_folder, "tessdata")}",
            Assert
                .Throws<AutomationException>(() => TesseractInstallation.FindIn([missing, Path.Combine(_folder, "tessdata")]))
                .Message,
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void Installation_LooksInTheRegistryThenInTheProgramFiles()
    {
        var name = @"Software\Darkraise.Win32UI.Tests." + Guid.NewGuid().ToString("N");
        using var root = Registry.CurrentUser.CreateSubKey(name);
        try
        {
            using (var machine = root.CreateSubKey(@"machine\SOFTWARE\Tesseract-OCR"))
                machine.SetValue("InstallDir", @"C:\Somewhere\Tesseract\");
            using (var user = root.CreateSubKey(@"user\SOFTWARE\Tesseract-OCR"))
            {
                user.SetValue("Path", @"D:\Mine");
                user.SetValue("InstallDir", @"relative\folder");
            }
            using var machineRoot = root.OpenSubKey("machine")!;
            using var userRoot = root.OpenSubKey("user")!;
            var usual = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Tesseract-OCR");
            Assert.Equal(
                [@"C:\Somewhere\Tesseract", @"D:\Mine", usual],
                TesseractInstallation.UsualFolders(machineRoot, userRoot)
            );
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(name);
        }
    }

    // Name the folder of an installed Tesseract with English data to run this one.
    [Fact]
    public void ARealTesseract_ReadsAndLocates()
    {
        var folder = Environment.GetEnvironmentVariable("DARKRAISE_TESSERACT");
        Assert.SkipWhen(string.IsNullOrEmpty(folder), "DARKRAISE_TESSERACT names no folder of an installed Tesseract.");
        using var engine = new TesseractOcrEngine("eng", folder);
        using var picture = new DrawnText(900, 260, 0x203040);
        picture.Write("Enter your new", 30, 20, 20, 0xFFFFFF);
        var place = picture.Write("Visitor Name", 200, 100, 20, 0xFFFFFF);
        picture.Write("Cancel", 600, 180, 20, 0xFFFFFF);
        var image = picture.ToImage();

        var found = OcrFinder.Find(image, "Visitor Name", engine, cancellationToken: Token);
        Assert.NotNull(found);
        Assert.InRange(found.Rect.Left, place.Left - 4, place.Left + 4);
        Assert.InRange(found.Rect.Right, place.Right - 4, place.Right + 4);
        Assert.InRange(found.Rect.Top, place.Top, place.Bottom);
        Assert.NotNull(OcrFinder.Find(image, "Cancel", engine, cancellationToken: Token));

        var small = DrawnText.Of("Lantern", 18, 213, 35, 6, 5, dark: true);
        Assert.NotNull(OcrFinder.Find(small, "Lantern", engine, cancellationToken: Token));

        var page = WindowsOcrEngineTests.FullPage(1920, 1080);
        for (var i = 0; i < 5; i++)
        {
            using var source = new CancellationTokenSource(150);
            Assert.ThrowsAny<OperationCanceledException>(() => engine.Recognize(page, 1, source.Token));
        }
        Assert.NotNull(OcrFinder.Find(small, "Lantern", engine, cancellationToken: Token));
    }

    private static nint Find(string name) =>
        name switch
        {
            "TessVersion" => (nint)(delegate* unmanaged[Cdecl]<byte*>)&Version,
            "TessBaseAPICreate" => (nint)(delegate* unmanaged[Cdecl]<nint>)&Create,
            "TessBaseAPIDelete" => (nint)(delegate* unmanaged[Cdecl]<nint, void>)&Delete,
            "TessBaseAPIInit5" => (nint)
                (delegate* unmanaged[Cdecl]<nint, byte*, int, byte*, int, byte**, int, byte**, byte**, nuint, int, int>)&Init,
            "TessBaseAPISetPageSegMode" => (nint)(delegate* unmanaged[Cdecl]<nint, int, void>)&SetPageMode,
            "TessBaseAPISetImage" => (nint)(delegate* unmanaged[Cdecl]<nint, byte*, int, int, int, int, void>)&SetImage,
            "TessBaseAPISetSourceResolution" => (nint)(delegate* unmanaged[Cdecl]<nint, int, void>)&SetResolution,
            "TessBaseAPIRecognize" => (nint)(delegate* unmanaged[Cdecl]<nint, nint, int>)&Recognize,
            "TessBaseAPIGetTsvText" => (nint)(delegate* unmanaged[Cdecl]<nint, int, byte*>)&GetTable,
            "TessDeleteText" => (nint)(delegate* unmanaged[Cdecl]<byte*, void>)&DeleteText,
            "TessBaseAPIClear" => (nint)(delegate* unmanaged[Cdecl]<nint, void>)&Clear,
            "TessMonitorCreate" => (nint)(delegate* unmanaged[Cdecl]<nint>)&CreateMonitor,
            "TessMonitorDelete" => (nint)(delegate* unmanaged[Cdecl]<nint, void>)&DeleteMonitor,
            "TessMonitorSetCancelFunc" => (nint)
                (delegate* unmanaged[Cdecl]<nint, delegate* unmanaged[Cdecl]<void*, int, byte>, void>)&SetCancel,
            "TessMonitorSetCancelThis" => (nint)(delegate* unmanaged[Cdecl]<nint, void*, void>)&SetCancelState,
            _ => 0,
        };

    private static void Log(string call)
    {
        lock (Calls)
            Calls.Add(call);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte* Version()
    {
        fixed (byte* version = "5.5.1-standin\0"u8) // a constant's bytes never move
            return version;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint Create()
    {
        Log("create");
        return 77;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Delete(nint api) => Log("delete");

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Init(
        nint api,
        byte* data,
        int size,
        byte* language,
        int engineMode,
        byte** configs,
        int configCount,
        byte** names,
        byte** values,
        nuint valueCount,
        int onlyNonDebug
    )
    {
        Log($"init {Marshal.PtrToStringUTF8((nint)language)} '{Encoding.UTF8.GetString(data, size)}' {engineMode}");
        return s_initResult;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void SetPageMode(nint api, int mode) => Log($"mode {mode}");

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void SetImage(nint api, byte* pixels, int width, int height, int bytesPerPixel, int stride)
    {
        Log("image");
        s_picture = new Span<byte>(pixels, stride * height).ToArray();
        s_layout = (width, height, bytesPerPixel, stride);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void SetResolution(nint api, int dotsPerInch) => Log($"resolution {dotsPerInch}");

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static int Recognize(nint api, nint monitor)
    {
        Log("recognize");
        Entered.Set();
        MayGoOn.Wait();
        return s_isCancelled(s_cancelState, 0) != 0 ? 0 : s_recognizeResult;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static byte* GetTable(nint api, int page)
    {
        Log("table");
        var text = Marshal.StringToCoTaskMemUTF8(s_table);
        Texts.Add(text);
        return (byte*)text;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void DeleteText(byte* text)
    {
        if (Texts.Remove((nint)text))
            Marshal.FreeCoTaskMem((nint)text);
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Clear(nint api) => Log("clear");

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint CreateMonitor()
    {
        Log("monitor");
        return 88;
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void DeleteMonitor(nint monitor) => Log("monitor gone");

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void SetCancel(nint monitor, delegate* unmanaged[Cdecl]<void*, int, byte> isCancelled) =>
        s_isCancelled = isCancelled;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void SetCancelState(nint monitor, void* state) => s_cancelState = state;
}
