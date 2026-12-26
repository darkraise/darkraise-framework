using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.Win32UI.Core;
using Microsoft.Win32.SafeHandles;

namespace Darkraise.Win32UI.Tests.Remote;

// The layouts are those of winbase.h, WinUser.h and wincred.h (Windows SDK 10.0.26100) for a 64-bit process. Each struct is read
// from bytes that count up from 0, so the value of a field shows where it stands and how long it is.
public sealed class NativeStructTests
{
    private const int InvalidHandle = 6;

    [Fact]
    public void Each_struct_is_as_long_as_the_one_of_Windows()
    {
        Assert.Equal(28, Unsafe.SizeOf<NativeMethods.DCB>());
        Assert.Equal(20, Unsafe.SizeOf<NativeMethods.COMMTIMEOUTS>());
        Assert.Equal(24, Unsafe.SizeOf<NativeMethods.COPYDATASTRUCT>());
        Assert.Equal(80, Unsafe.SizeOf<NativeMethods.CREDENTIALW>());
    }

    [Fact]
    public void The_fields_of_a_DCB_stand_where_Windows_has_them()
    {
        NativeMethods.DCB dcb = CountingUp<NativeMethods.DCB>();

        Assert.Equal(0x03020100u, dcb.DCBlength);
        Assert.Equal(0x07060504u, dcb.BaudRate);
        Assert.Equal(0x0B0A0908u, dcb.Flags);
        Assert.Equal(0x0D0C, dcb.wReserved);
        Assert.Equal(0x0F0E, dcb.XonLim);
        Assert.Equal(0x1110, dcb.XoffLim);
        Assert.Equal(0x12, dcb.ByteSize);
        Assert.Equal(0x13, dcb.Parity);
        Assert.Equal(0x14, dcb.StopBits);
        Assert.Equal(0x15, dcb.XonChar);
        Assert.Equal(0x16, dcb.XoffChar);
        Assert.Equal(0x17, dcb.ErrorChar);
        Assert.Equal(0x18, dcb.EofChar);
        Assert.Equal(0x19, dcb.EvtChar);
        Assert.Equal(0x1B1A, dcb.wReserved1);
    }

    [Fact]
    public void The_fields_of_COMMTIMEOUTS_stand_where_Windows_has_them()
    {
        NativeMethods.COMMTIMEOUTS timeouts = CountingUp<NativeMethods.COMMTIMEOUTS>();

        Assert.Equal(0x03020100u, timeouts.ReadIntervalTimeout);
        Assert.Equal(0x07060504u, timeouts.ReadTotalTimeoutMultiplier);
        Assert.Equal(0x0B0A0908u, timeouts.ReadTotalTimeoutConstant);
        Assert.Equal(0x0F0E0D0Cu, timeouts.WriteTotalTimeoutMultiplier);
        Assert.Equal(0x13121110u, timeouts.WriteTotalTimeoutConstant);
    }

    [Fact]
    public void The_fields_of_a_COPYDATASTRUCT_stand_where_Windows_has_them()
    {
        NativeMethods.COPYDATASTRUCT data = CountingUp<NativeMethods.COPYDATASTRUCT>();

        Assert.Equal(0x0706050403020100UL, (ulong)data.dwData);
        Assert.Equal(0x0B0A0908u, data.cbData);
        Assert.Equal(0x1716151413121110L, (long)data.lpData);
    }

    [Fact]
    public void The_fields_of_a_CREDENTIALW_stand_where_Windows_has_them()
    {
        NativeMethods.CREDENTIALW credential = CountingUp<NativeMethods.CREDENTIALW>();

        Assert.Equal(0x03020100u, credential.Flags);
        Assert.Equal(0x07060504u, credential.Type);
        Assert.Equal(0x0F0E0D0C0B0A0908L, (long)credential.TargetName);
        Assert.Equal(0x1716151413121110L, (long)credential.Comment);
        Assert.Equal(0x1B1A1918u, credential.LastWrittenLow);
        Assert.Equal(0x1F1E1D1Cu, credential.LastWrittenHigh);
        Assert.Equal(0x23222120u, credential.CredentialBlobSize);
        Assert.Equal(0x2F2E2D2C2B2A2928L, (long)credential.CredentialBlob);
        Assert.Equal(0x33323130u, credential.Persist);
        Assert.Equal(0x37363534u, credential.AttributeCount);
        Assert.Equal(0x3F3E3D3C3B3A3938L, (long)credential.Attributes);
        Assert.Equal(0x4746454443424140L, (long)credential.TargetAlias);
        Assert.Equal(0x4F4E4D4C4B4A4948L, (long)credential.UserName);
    }

    // A break, a line or a setting takes effect on a port alone, and no machine that runs the tests has to have one. A handle
    // that is none shows for each import that Windows has the function and that its error arrives.
    [Fact]
    public void Each_serial_import_reaches_Windows()
    {
        using var none = new SafeFileHandle(NativeMethods.INVALID_HANDLE_VALUE, ownsHandle: false);
        var dcb = new NativeMethods.DCB { DCBlength = 28 };
        var timeouts = new NativeMethods.COMMTIMEOUTS();

        (string Name, int Error)[] refused =
        [
            ("SetupComm", ErrorOf(NativeMethods.SetupComm(none, 4096, 4096))),
            ("GetCommState", ErrorOf(NativeMethods.GetCommState(none, ref dcb))),
            ("SetCommState", ErrorOf(NativeMethods.SetCommState(none, in dcb))),
            ("SetCommTimeouts", ErrorOf(NativeMethods.SetCommTimeouts(none, in timeouts))),
            ("SetCommBreak", ErrorOf(NativeMethods.SetCommBreak(none))),
            ("ClearCommBreak", ErrorOf(NativeMethods.ClearCommBreak(none))),
            ("EscapeCommFunction", ErrorOf(NativeMethods.EscapeCommFunction(none, NativeMethods.SETDTR))),
            ("ClearCommError", ErrorOf(NativeMethods.ClearCommError(none, out _, 0))),
        ];

        Assert.All(refused, call => Assert.Equal((call.Name, InvalidHandle), call));
    }

    // Were the call to fail, the plain block would name Pageant's pipe, and no Pageant would be found by it.
    [Fact]
    public unsafe void CryptProtectMemory_turns_a_block_into_the_same_other_one_each_time()
    {
        byte[] plain = new byte[16];
        "Pageant"u8.CopyTo(plain);
        byte[] first = [.. plain];
        byte[] second = [.. plain];

        fixed (byte* one = first)
        fixed (byte* two = second)
        {
            Assert.True(NativeMethods.CryptProtectMemory(one, 16, NativeMethods.CRYPTPROTECTMEMORY_CROSS_PROCESS));
            Assert.True(NativeMethods.CryptProtectMemory(two, 16, NativeMethods.CRYPTPROTECTMEMORY_CROSS_PROCESS));
        }

        Assert.Equal(first, second);
        Assert.NotEqual(plain, first);
    }

    private static int ErrorOf(bool succeeded) => succeeded ? 0 : Marshal.GetLastPInvokeError();

    private static T CountingUp<T>()
        where T : unmanaged
    {
        Span<byte> bytes = stackalloc byte[Unsafe.SizeOf<T>()];
        for (int i = 0; i < bytes.Length; i++)
        {
            bytes[i] = (byte)i;
        }

        return MemoryMarshal.Read<T>(bytes);
    }
}
