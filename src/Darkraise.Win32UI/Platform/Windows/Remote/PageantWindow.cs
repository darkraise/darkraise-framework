using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Darkraise.Remote;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Remote;

// The window of Pageant, which every version has, and gpg-agent and others too. A request goes into shared memory whose name a
// WM_COPYDATA message carries, and the answer takes its place there. Both have their length in front, as on a pipe.
[Experimental("DRREMOTE001")]
internal static class PageantWindow
{
    // The size of the shared memory: a length and its message.
    public const int MaxMessage = 262_144;

    // Tells Pageant what a WM_COPYDATA is about (AGENT_COPYDATA_ID in PuTTY's source).
    private const nuint CopyDataId = 0x804E50BA;

    // Pageant's thread answers only once its user has typed a passphrase it may be asking for.
    private const uint AnswerMilliseconds = 10 * 60 * 1000;

    // The window gave 0, and Windows knows of no error.
    private const int NoError = -1;

    // Of each kind in one walk. Any program can make windows with this name, also while the walk goes on.
    private const int MaxWindows = 64;

    // The first window of the class and title whose program runs as the user, or 0.
    public static nint Find(string className, string title)
    {
        SecurityIdentifier user = PageantPipes.CurrentUser();
        return FirstOf(
            (parent, previous) => NativeMethods.FindWindowExW(parent, previous, className, title),
            window => IsOwnedBy(window, user)
        );
    }

    // Walks the top-level windows and then those that only take messages. gpg-agent's is one of these, and the first walk does
    // not reach it behind another program's window. `next` gives the window behind `previous` under `parent`, or 0. It gives 0 as
    // well when `previous` has closed meanwhile, which may hide ours behind it, so a walk that found none is done once more.
    public static nint FirstOf(Func<nint, nint, nint> next, Func<nint, bool> isOurs)
    {
        nint found = WalkOnce(next, isOurs);
        return found != 0 ? found : WalkOnce(next, isOurs);
    }

    // Returns 0 when the window has answered, else the error of Windows, and NoError when there is none: a window that does not
    // know the message, or refuses the request, says no more than that. The time is limited, but not by SMTO_ABORTIFHUNG: a
    // thread that waits for a passphrase looks hung.
    public static unsafe int Send(nint window, string mappingName)
    {
        byte[] name = Encoding.ASCII.GetBytes(mappingName + "\0");
        fixed (byte* start = name)
        {
            var data = new NativeMethods.COPYDATASTRUCT
            {
                dwData = CopyDataId,
                cbData = (uint)name.Length,
                lpData = (nint)start,
            };
            nint sent = NativeMethods.SendMessageTimeoutW(
                window,
                NativeMethods.WM_COPYDATA,
                0,
                (nint)(&data),
                NativeMethods.SMTO_ERRORONEXIT,
                AnswerMilliseconds,
                out nint result
            );
            int error = Marshal.GetLastPInvokeError();
            return sent != 0 && result > 0 ? 0
                : sent == 0 && error != 0 ? error
                : NoError;
        }
    }

    // The memory of a request in the words of SDDL: it belongs to the user, and nobody else may open it. Pageant compares the
    // owner with its user, and without a word an elevated program's memory would belong to a group.
    public static string DescriptorOf(SecurityIdentifier user) => $"O:{user}D:P(A;;GA;;;{user})";

    // A process or a token that does not open belongs to somebody else. Windows would refuse the message as well.
    public static bool IsOwnedBy(nint window, SecurityIdentifier user)
    {
        _ = NativeMethods.GetWindowThreadProcessId(window, out uint processId);
        nint process = NativeMethods.OpenProcess(NativeConstants.PROCESS_QUERY_LIMITED_INFORMATION, false, processId);
        if (process == 0)
        {
            return false;
        }

        try
        {
            if (!NativeMethods.OpenProcessToken(process, NativeMethods.TOKEN_QUERY, out nint token))
            {
                return false;
            }

            try
            {
                using var identity = new WindowsIdentity(token);
                return identity.User == user;
            }
            finally
            {
                _ = NativeMethods.CloseHandle(token);
            }
        }
        finally
        {
            _ = NativeMethods.CloseHandle(process);
        }
    }

    // Puts the request, a length and its message, into shared memory, has `send` tell Pageant the memory's name, and takes the
    // answer out, which has the same form. `send` has the results of Send. The memory has a new name each time; a test gives one
    // that somebody has taken.
    public static unsafe byte[] Exchange(ReadOnlySpan<byte> request, Func<string, int> send, string? mappingName = null)
    {
        nint descriptor = 0;
        nint mapping = 0;
        nint view = 0;
        try
        {
            if (
                !NativeMethods.ConvertStringSecurityDescriptorToSecurityDescriptorW(
                    DescriptorOf(PageantPipes.CurrentUser()),
                    NativeMethods.SDDL_REVISION_1,
                    out descriptor,
                    0
                )
            )
            {
                throw NotHandedOver(Marshal.GetLastPInvokeError());
            }

            var attributes = new SECURITY_ATTRIBUTES
            {
                Length = (uint)sizeof(SECURITY_ATTRIBUTES),
                SecurityDescriptor = descriptor,
            };
            string name = mappingName ?? "PageantRequest" + RandomNumberGenerator.GetHexString(32, lowercase: true);
            mapping = NativeMethods.CreateFileMappingW(
                NativeMethods.INVALID_HANDLE_VALUE,
                (nint)(&attributes),
                NativeMethods.PAGE_READWRITE,
                0,
                MaxMessage,
                name
            );
            int error = Marshal.GetLastPInvokeError();

            // One that exists already is opened, and was made by somebody else.
            if (mapping == 0 || error == NativeMethods.ERROR_ALREADY_EXISTS)
            {
                throw NotHandedOver(error);
            }

            view = NativeMethods.MapViewOfFile(mapping, NativeMethods.FILE_MAP_WRITE, 0, 0, 0);
            if (view == 0)
            {
                throw NotHandedOver(Marshal.GetLastPInvokeError());
            }

            var memory = new Span<byte>((void*)view, MaxMessage);
            request.CopyTo(memory);
            int result = send(name);
            if (result != 0)
            {
                throw NotAnswered(result);
            }

            return TakeAnswer(memory);
        }
        finally
        {
            if (view != 0)
            {
                _ = NativeMethods.UnmapViewOfFile(view);
            }

            if (mapping != 0)
            {
                _ = NativeMethods.CloseHandle(mapping);
            }

            if (descriptor != 0)
            {
                _ = NativeMethods.LocalFree(descriptor);
            }
        }
    }

    private static nint WalkOnce(Func<nint, nint, nint> next, Func<nint, bool> isOurs)
    {
        nint[] parents = [0, NativeConstants.HWND_MESSAGE];
        foreach (nint parent in parents)
        {
            nint window = 0;
            for (int i = 0; i < MaxWindows; i++)
            {
                window = next(parent, window);
                if (window == 0)
                {
                    break;
                }

                if (isOurs(window))
                {
                    return window;
                }
            }
        }

        return 0;
    }

    // The memory is still open to whoever answered, so its length is read once and written again into the copy: what goes on to
    // the reader has the length it says.
    private static byte[] TakeAnswer(ReadOnlySpan<byte> memory)
    {
        int length = PageantStream.ReadLength(memory, "Pageant's answer");
        byte[] answer = memory[..(PageantStream.LengthSize + length)].ToArray();
        BinaryPrimitives.WriteInt32BigEndian(answer, length);
        return answer;
    }

    private static RemoteConnectionException NotAnswered(int error)
    {
        string what = error switch
        {
            // A program with fewer rights than Pageant's may not send to its window.
            NativeMethods.ERROR_ACCESS_DENIED => "Pageant's window refused the request",
            NativeMethods.ERROR_INVALID_WINDOW_HANDLE => "Pageant's window is gone",
            NativeMethods.ERROR_TIMEOUT => $"Pageant did not answer the request in {AnswerMilliseconds / 60_000} minutes",
            _ => "Pageant did not answer the request",
        };
        return error == NoError
            ? new RemoteConnectionException(what + ".", isTransient: true)
            : new RemoteConnectionException(
                string.Create(CultureInfo.InvariantCulture, $"{what} (Windows error {error})."),
                isTransient: true,
                innerException: new Win32Exception(error)
            );
    }

    private static RemoteConnectionException NotHandedOver(int error) =>
        new(
            string.Create(CultureInfo.InvariantCulture, $"The request could not be handed to Pageant (Windows error {error})."),
            isTransient: true,
            innerException: new Win32Exception(error)
        );
}
