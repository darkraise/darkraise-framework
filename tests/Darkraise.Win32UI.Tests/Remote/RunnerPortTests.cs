using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.Win32UI.Remote;
using Microsoft.Win32.SafeHandles;
using static Darkraise.Win32UI.Core.NativeMethods;

namespace Darkraise.Win32UI.Tests.Remote;

// A serial port of GitHub's runner, where it has one: the job prints whether it has. These are the runner tests that may skip there.
public sealed class RunnerPortTests
{
    private const uint CheckParity = 1 << 1;

    [Fact(Timeout = RunnerMachine.Limit)]
    public async Task A_port_of_the_runner_opens_and_keeps_its_settings()
    {
        Assert.SkipUnless(RunnerMachine.IsHere, RunnerMachine.Reason);
        string? name = SerialTerminal.GetPortNames() is [string first, ..] ? first : null;
        Assert.SkipUnless(name is not null, "This runner has no serial port.");
        CancellationToken cancellationToken = TestContext.Current.CancellationToken;

        // Two sets that differ in all that is read back, so that neither is what the driver had anyway.
        SerialTerminalOptions[] sets =
        [
            new(name)
            {
                BaudRate = 9600,
                DtrActive = false,
                RtsActive = false,
            },
            new(name)
            {
                BaudRate = 115200,
                DataBits = 7,
                Parity = SerialParity.Even,
                FlowControl = SerialFlowControl.RtsCts,
            },
        ];
        foreach (SerialTerminalOptions options in sets)
        {
            await using (await SerialTerminal.OpenAsync(options, cancellationToken))
            {
                // Open for its owner alone.
                Assert.Equal(INVALID_HANDLE_VALUE, OpenPort(name));
            }

            using var handle = new SafeFileHandle(OpenPort(name), ownsHandle: true);
            Assert.False(handle.IsInvalid);
            SerialDevice.Apply(SerialCalls.Windows, handle, options);
            var kept = new DCB { DCBlength = (uint)Unsafe.SizeOf<DCB>() };
            Assert.True(GetCommState(handle, ref kept), $"Windows error {Marshal.GetLastPInvokeError()}");
            DCB wanted = SerialDevice.Configure(kept, options);
            // The driver is never told of fParity: Windows gives it 0 back (run 51907541593), and the parity itself as it was set.
            Assert.Equal(
                (wanted.BaudRate, wanted.ByteSize, wanted.Parity, wanted.StopBits, wanted.Flags & ~CheckParity),
                (kept.BaudRate, kept.ByteSize, kept.Parity, kept.StopBits, kept.Flags & ~CheckParity)
            );
        }
    }

    private static nint OpenPort(string name) =>
        CreateFileW(@"\\.\" + name, GENERIC_READ | GENERIC_WRITE, 0, 0, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, 0);
}
