using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Win32UI.Remote;

/// <summary>An open serial port, as its driver has it.</summary>
/// <remarks>
/// <para>
/// A read, a write or a probe that throws means that the port is gone, unless it was cancelled. A break or a line that throws
/// may also mean that the device has none.
/// </para>
/// <para>
/// Any member may do its work, or hang in the driver, before it returns: a read and a write too. So none is called from the
/// thread of a caller.
/// </para>
/// </remarks>
[Experimental("DRREMOTE001")]
internal interface ISerialDevice : IAsyncDisposable
{
    /// <summary>Reads what the port has received, or waits for the first byte of it.</summary>
    /// <returns>The number of bytes read. A 0 says that the driver had nothing, and is no end.</returns>
    ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken);

    /// <summary>Completes when the driver has taken every byte.</summary>
    ValueTask WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken);

    /// <summary>Asks the driver for the line errors since the last call, the <c>CE_</c> flags of Windows.</summary>
    /// <exception cref="Win32Exception">The port is gone.</exception>
    uint Probe();

    /// <summary>Starts a break or ends it.</summary>
    /// <exception cref="Win32Exception">The device has no break, or the port is gone.</exception>
    void SetBreak(bool active);

    /// <summary>Raises the line DTR or lowers it.</summary>
    /// <exception cref="Win32Exception">The device has no such line, or the port is gone.</exception>
    void SetDtr(bool active);

    /// <summary>Raises the line RTS or lowers it.</summary>
    /// <exception cref="Win32Exception">The device has no such line, or the port is gone.</exception>
    void SetRts(bool active);
}
