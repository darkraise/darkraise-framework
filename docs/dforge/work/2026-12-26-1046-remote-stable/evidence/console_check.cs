// `connect` on a console of Windows with keys, as by-hand.md 4 and 5 have it but for what only an eye can judge: cmd.exe, and once
// PowerShell, in a pseudo console starts the sample's own program, which logs in at the scripted server of the tests over a port of this machine.
// Start it with console_check.sh, which says what it needs. Five consoles at once; exit 0 when every line says ok, else 1.

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Darkraise.Remote;
using Darkraise.Remote.Testing;
using Darkraise.Tests.Remote.Sample;

string sample = args[0];
var limit = TimeSpan.FromSeconds(20);
bool isAllWell = true;
// A program started by `timeout` may have Ctrl+C switched off, and what it starts inherits that.
PseudoConsole.HeedCtrlC();

await Task.WhenAll(ShellAsync(), CancelAsync(), CutOffAsync(), CloseAsync(), PowerShellAsync());
Console.WriteLine(isAllWell ? "all is well" : "something is wrong");
return isAllWell ? 0 : 1;

void Report(string what, bool isWell, string seen = "")
{
    isAllWell &= isWell;
    Console.WriteLine($"{(isWell ? "ok   " : "WRONG")} {what}{(isWell ? "" : $"\n--- seen: {seen}\n---")}");
}

// The password with Backspace, every key to the shell, the window's new size, the status, and the console as before.
async Task ShellAsync()
{
    var typed = new MemoryStream();
    PeerSession? shell = null;
    var end = new TaskCompletionSource();
    await using var server = new SampleServer
    {
        Methods = ["password"],
        Program = Shell(async session =>
        {
            shell = session;
            await session.Output.WriteAsync("READY \e[32mgrün €😀\e[0m\r\n"u8.ToArray());
            byte[] read = new byte[256];
            int count;
            while (!end.Task.IsCompleted && (count = await session.Input.ReadAsync(read)) > 0)
            {
                lock (typed)
                    typed.Write(read, 0, count);
                if (read.AsSpan(0, count).Contains((byte)'q'))
                    break;
            }
            await session.ExitAsync(3);
        }),
    };
    using var console = new PseudoConsole(200, 40);
    await console.SayAsync("chcp 437", "437");
    console.Type(await CommandAsync(server) + "\r");
    await console.WaitAsync("Password of ");
    console.Type("pass\e[DwordX\x7f\r");
    bool isIn = await console.WaitAsync("READY");
    Report("a password with an arrow and Backspace in it logs in", isIn, console.Text);
    Report("nothing of the password is shown", IsPromptEmpty(console), console.Text);
    Report("what the shell writes is shown, in and beyond the code page", await console.WaitAsync("grün €😀"), console.Text);
    if (!isIn)
        return;

    foreach ((string name, string keys, string expected) in new[]
    {
        ("ä€😀", "ä€😀", "ä€😀"),
        ("the arrow up", "\e[A", "\e[A"),
        ("Tab", "\t", "\t"),
        ("Ctrl+C", "\x03", "\x03"),
        ("Ctrl+D", "\x04", "\x04"),
        ("Enter", "\r", "\r"),
    })
    {
        lock (typed)
            typed.SetLength(0);
        console.Type(keys);
        bool hasCome = await UntilAsync(() => Typed() == expected);
        Report($"the shell gets {name}", hasCome, Convert.ToHexString(Encoding.UTF8.GetBytes(Typed())));
    }

    console.Resize(121, 33);
    Report("the shell learns the new size", await UntilAsync(() => shell!.Size == new TerminalSize(121, 33)), $"{shell!.Size}");
    console.Type("q");
    await console.WaitAsync(">", from: console.Mark());
    Report("the status of the shell", await console.SayAsync("echo [%ERRORLEVEL%]", "[3]"), console.Text);
    Report("the code page is as before", await console.SayAsync("chcp", ": 437"), console.Text);
    // cmd's own line editing: what is typed is shown, and the arrow up brings the last line back.
    int mark = console.Mark();
    console.Type("rem seen");
    Report("what is typed is shown again", await console.WaitAsync("rem seen", mark), console.Text);
    console.Type("\r");
    await console.WaitAsync(">", console.Mark());
    mark = console.Mark();
    console.Type("\e[A");
    Report("the arrow up brings the last line back", await console.WaitAsync("rem seen", mark), console.Text);

    string Typed()
    {
        lock (typed)
            return Encoding.UTF8.GetString(typed.ToArray());
    }
}

// Ctrl+C at the password. That the next Ctrl+C ends a program says that the console makes a signal of it again.
async Task CancelAsync()
{
    await using var server = new SampleServer { Methods = ["password"] };
    using var console = new PseudoConsole(200, 40);
    Report("Ctrl+C ends a program before connect (the control)", await EndsPingAsync(), console.Text);
    console.Type(await CommandAsync(server) + "\r");
    await console.WaitAsync("Password of ");
    console.Type("half\x03");
    Report("Ctrl+C at the password says so", await console.WaitAsync("cancelled"), console.Text);
    Report("... and the status is 255", await console.SayAsync("echo [%ERRORLEVEL%]", "[255]"), console.Text);
    Report("... and nothing typed was shown", !console.Text.Contains("half"), console.Text);
    Report("... and Ctrl+C ends a program again", await EndsPingAsync(), console.Text);

    async Task<bool> EndsPingAsync()
    {
        await console.SayAsync("ping -n 30 127.0.0.1", "TTL");
        int mark = console.Mark();
        console.Type("\x03");
        return await console.WaitAsync("Control-C", mark);
    }
}

// F304 and N3: the host hangs up while the password is typed, and the next question shows its answer.
async Task CutOffAsync()
{
    await using var server = new SampleServer
    {
        User = PeerKeys.RsaUser,
        KeyFile = PeerKeys.RsaUserFile,
        LoginAlgorithms = ["ssh-rsa"],
        Methods = ["publickey", "password"],
    };
    using var console = new PseudoConsole(200, 40);
    console.Type(await CommandAsync(server) + "\r");
    await console.WaitAsync("Password of ");
    console.Type("hun");
    await Task.Delay(300);
    server.Cut();
    Report("after a hang-up the next question waits for Enter", await console.WaitAsync("Press Enter to go on"), console.Text);
    console.Type("ter2\r");
    bool isAsked = await console.WaitAsync("Allow that for this one connect?");
    int mark = console.Mark();
    console.Type("nope7\r");
    bool isShown = await console.WaitAsync("nope7", mark);
    Report("... then it is put, and shows its answer", isAsked && isShown, console.Text);
    Report("... and the status is 255", await console.SayAsync("echo [%ERRORLEVEL%]", "[255]"), console.Text);
    Report("... and no part of the password was shown", !console.Text.Contains("hun") && !console.Text.Contains("ter2"), console.Text);
}

// The same program from PowerShell, whose line editor sets modes of its own.
async Task PowerShellAsync()
{
    await using var server = new SampleServer
    {
        Methods = ["password"],
        Program = Shell(async session =>
        {
            await session.Output.WriteAsync("READY\r\n"u8.ToArray());
            byte[] read = new byte[256];
            int count;
            while ((count = await session.Input.ReadAsync(read)) > 0 && !read.AsSpan(0, count).Contains((byte)'q')) { }
            await session.ExitAsync(3);
        }),
    };
    using var console = new PseudoConsole(200, 40, "powershell.exe -NoLogo -NoProfile");
    await console.WaitAsync("PS ");
    console.Type($"& {await CommandAsync(server)}\r");
    await console.WaitAsync("Password of ");
    console.Type("password\r");
    Report("PowerShell: the login", await console.WaitAsync("READY"), console.Text);
    Report("PowerShell: nothing of the password is shown", IsPromptEmpty(console), console.Text);
    int mark = console.Mark();
    console.Type("q");
    await console.WaitAsync("PS ", mark);
    Report("PowerShell: the status of the shell", await console.SayAsync("\"[$LASTEXITCODE]\"", "[3]"), console.Text);
    mark = console.Mark();
    console.Type("'seen'");
    Report("PowerShell: what is typed is shown again", await console.WaitAsync("'seen'", mark), console.Text);
}

// The window is closed in the shell.
async Task CloseAsync()
{
    var gone = new TaskCompletionSource();
    await using var server = new SampleServer
    {
        Program = Shell(async session =>
        {
            await session.Output.WriteAsync("READY\r\n"u8.ToArray());
            try
            {
                byte[] read = new byte[256];
                while (await session.Input.ReadAsync(read) > 0) { }
            }
            finally
            {
                gone.TrySetResult();
            }
        }),
    };
    using var console = new PseudoConsole(200, 40);
    console.Type(await CommandAsync(server) + "\r");
    bool isIn = await console.WaitAsync("READY");
    console.Dispose();
    Report("the shell ends with its window", isIn && await Task.WhenAny(gone.Task, Task.Delay(limit)) == gone.Task, console.Text);
}

// Whether nothing, no star either, stands behind the question for the password on its line.
static bool IsPromptEmpty(PseudoConsole console) =>
    Regex.IsMatch(console.Text, @"Password of user@127\.0\.0\.1:\d+: *\r?\n");

static Func<PeerSession, Task<bool>> Shell(Func<PeerSession, Task> run) =>
    async session =>
    {
        if (session.Start != "shell")
            return false;
        await run(session);
        return true;
    };

async Task<string> CommandAsync(SampleServer server) => $"\"{sample}\" {string.Join(' ', await server.CommandLineAsync())}";

async Task<bool> UntilAsync(Func<bool> isSo)
{
    for (var watch = Stopwatch.StartNew(); watch.Elapsed < TimeSpan.FromSeconds(5); await Task.Delay(20))
        if (isSo())
            return true;
    return isSo();
}

// A shell in a console without a window. Its program ends with it, and with this one.
internal sealed partial class PseudoConsole : IDisposable
{
    private readonly StringBuilder _shown = new();
    private readonly Stream _keys;
    private readonly nint _console;
    private readonly nint _process;
    private int _isOver;

    public PseudoConsole(short columns, short rows, string shell = "cmd.exe /d /q /k prompt $g")
    {
        Require(CreatePipe(out nint keysRead, out nint keysWrite, 0, 0));
        Require(CreatePipe(out nint shownRead, out nint shownWrite, 0, 0));
        Marshal.ThrowExceptionForHR(CreatePseudoConsole(new Coordinates(columns, rows), keysRead, shownWrite, 0, out _console));
        CloseHandle(keysRead);
        CloseHandle(shownWrite);
        _keys = new FileStream(new Microsoft.Win32.SafeHandles.SafeFileHandle(keysWrite, true), FileAccess.Write, 0);
        var shown = new FileStream(new Microsoft.Win32.SafeHandles.SafeFileHandle(shownRead, true), FileAccess.Read, 0);

        nint size = 0;
        InitializeProcThreadAttributeList(0, 1, 0, ref size);
        nint list = Marshal.AllocHGlobal(size);
        Require(InitializeProcThreadAttributeList(list, 1, 0, ref size));
        Require(UpdateProcThreadAttribute(list, 0, 0x20016, _console, nint.Size, 0, 0));
        // STARTF_USESTDHANDLES with none: else the program gets the redirected ones of this program.
        var start = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>(), Flags = 0x100, Attributes = list };
        char[] line = (shell + "\0").ToCharArray();
        Require(CreateProcess(null, line, 0, 0, false, 0x80000, 0, null, ref start, out ProcessInformation made));
        CloseHandle(made.Thread);
        _process = made.Process;
        _ = Task.Run(() => Read(shown));
    }

    // What it has shown, without the sequences; a move to the right stands for spaces.
    public string Text
    {
        get
        {
            string text;
            lock (_shown)
                text = _shown.ToString();
            text = Right().Replace(text, static move => new string(' ', int.Parse(move.Groups[1].Value)));
            return Sequence().Replace(text, "");
        }
    }

    public static void HeedCtrlC() => SetConsoleCtrlHandler(0, false);

    public int Mark() => Text.Length;

    public void Type(string keys)
    {
        _keys.Write(Encoding.UTF8.GetBytes(keys));
        _keys.Flush();
    }

    // A line for cmd, and whether the text comes behind it.
    public async Task<bool> SayAsync(string line, string expected)
    {
        int mark = Mark();
        Type(line + "\r");
        return await WaitAsync(expected, mark);
    }

    public async Task<bool> WaitAsync(string text, int from = 0)
    {
        for (var watch = Stopwatch.StartNew(); watch.Elapsed < TimeSpan.FromSeconds(20); await Task.Delay(30))
        {
            string shown = Text;
            if (shown.Length >= from && shown.IndexOf(text, from, StringComparison.Ordinal) >= 0)
                return true;
        }
        return false;
    }

    public void Resize(short columns, short rows) =>
        Marshal.ThrowExceptionForHR(ResizePseudoConsole(_console, new Coordinates(columns, rows)));

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _isOver, 1) == 0)
        {
            ClosePseudoConsole(_console);
            CloseHandle(_process);
            _keys.Dispose();
        }
    }

    private void Read(Stream shown)
    {
        var decoder = Encoding.UTF8.GetDecoder();
        byte[] read = new byte[4096];
        char[] text = new char[4096];
        try
        {
            int count;
            while ((count = shown.Read(read)) > 0)
            {
                int length = decoder.GetChars(read, 0, count, text, 0);
                lock (_shown)
                    _shown.Append(text, 0, length);
            }
        }
        catch (IOException) { }
    }

    private static void Require(bool isDone)
    {
        if (!isDone)
            throw new IOException(Marshal.GetLastPInvokeErrorMessage());
    }

    [GeneratedRegex(@"\e\[(\d+)C")]
    private static partial Regex Right();

    [GeneratedRegex(@"\e\][^\a\e]*(\a|\e\\)|\e\[[0-9;?<>=]*[ -/]*[@-~]|\e[()][A-Z0-9]|\e[=>78]")]
    private static partial Regex Sequence();

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Coordinates(short X, short Y);

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfo
    {
        public int Size;
        public nint Reserved, Desktop, Title;
        public int X, Y, Width, Height, Columns, Rows, Fill, Flags;
        public short Show, Reserved2;
        public nint Reserved3, Input, Output, Error;
        public nint Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public nint Process, Thread;
        public int ProcessId, ThreadId;
    }

    [DllImport("kernel32", SetLastError = true)]
    private static extern bool CreatePipe(out nint read, out nint write, nint security, int size);

    [DllImport("kernel32")]
    private static extern int CreatePseudoConsole(Coordinates size, nint input, nint output, uint flags, out nint console);

    [DllImport("kernel32")]
    private static extern int ResizePseudoConsole(nint console, Coordinates size);

    [DllImport("kernel32")]
    private static extern void ClosePseudoConsole(nint console);

    [DllImport("kernel32", SetLastError = true)]
    private static extern bool InitializeProcThreadAttributeList(nint list, int count, int flags, ref nint size);

    [DllImport("kernel32", SetLastError = true)]
    private static extern bool UpdateProcThreadAttribute(nint list, uint flags, nint attribute, nint value, nint size, nint old, nint oldSize);

    [DllImport("kernel32", EntryPoint = "CreateProcessW", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CreateProcess(string? name, [In, Out] char[] line, nint process, nint thread, bool inherits, uint flags,
        nint environment, string? folder, ref StartupInfo start, out ProcessInformation made);

    [DllImport("kernel32")]
    private static extern bool SetConsoleCtrlHandler(nint handler, bool isIgnored);

    [DllImport("kernel32")]
    private static extern bool CloseHandle(nint handle);
}
