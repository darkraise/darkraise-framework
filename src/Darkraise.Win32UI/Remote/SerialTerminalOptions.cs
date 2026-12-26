using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Logging;
using Darkraise.Remote;

namespace Darkraise.Win32UI.Remote;

/// <summary>Which serial port to open, and how.</summary>
/// <remarks>
/// <see cref="SerialTerminal.OpenAsync"/> copies the options before it checks them, so a later change does not reach a terminal
/// that is open. Before that only the constructor checks something, that the name is not null.
/// </remarks>
[Experimental("DRREMOTE001")]
public sealed class SerialTerminalOptions
{
    /// <summary>Creates options for a port: 9600 baud, 8 data bits, no parity, one stop bit and no flow control.</summary>
    /// <param name="portName">The name of the port, as <see cref="PortName"/> has it.</param>
    /// <exception cref="ArgumentNullException"><paramref name="portName"/> is null.</exception>
    public SerialTerminalOptions(string portName)
    {
        ArgumentNullException.ThrowIfNull(portName);
        PortName = portName;
    }

    /// <summary>
    /// The name of the port as <see cref="SerialTerminal.GetPortNames()"/> gives it, such as <c>COM3</c> or <c>COM12</c>: 1 to 64
    /// letters, digits, <c>_</c>, <c>-</c> or <c>#</c>.
    /// </summary>
    public string PortName { get; set; }

    /// <summary>
    /// The speed in bits per second, at least 1. The default is 9600. A driver may refuse one that it does not have.
    /// </summary>
    public int BaudRate { get; set; } = 9600;

    /// <summary>The number of data bits in a character, from 5 to 8. The default is 8.</summary>
    public int DataBits { get; set; } = 8;

    /// <summary>The parity bit. The default is <see cref="SerialParity.None"/>.</summary>
    public SerialParity Parity { get; set; }

    /// <summary>The stop bits. The default is <see cref="SerialStopBits.One"/>.</summary>
    public SerialStopBits StopBits { get; set; }

    /// <summary>The flow control. The default is <see cref="SerialFlowControl.None"/>.</summary>
    public SerialFlowControl FlowControl { get; set; }

    /// <summary>
    /// Whether the line DTR is raised or lowered as soon as the port is open. The default is true, which most devices need before
    /// they talk. Some boards, the Arduino Uno among them, restart when it rises. False is no promise that such a board goes on:
    /// the driver may raise the line at the open itself, before the options reach it, as Windows' own does unless the last
    /// program left it low. A board whose reset hangs on both lines, as that of an ESP32 does, is held in reset by RTS raised
    /// alone, so it needs <see cref="RtsActive"/> false as well. It is without effect with
    /// <see cref="SerialFlowControl.DsrDtr"/>, which drives the line itself.
    /// </summary>
    public bool DtrActive { get; set; } = true;

    /// <summary>
    /// Whether the line RTS is raised or lowered as soon as the port is open. The default is true. The driver may raise it at the
    /// open itself, as with <see cref="DtrActive"/>. Raised while DTR is low it holds some boards in reset. It is without
    /// effect with <see cref="SerialFlowControl.RtsCts"/>, which drives the line itself.
    /// </summary>
    public bool RtsActive { get; set; } = true;

    /// <summary>
    /// The logger the terminal writes to, or null, the default, for none. No line holds what was sent or received. It is called
    /// from the tasks that serve the terminal, so it must not block.
    /// </summary>
    public ISimpleLogger? Logger { get; set; }

    internal SerialTerminalOptions Copy() => (SerialTerminalOptions)MemberwiseClone();

    /// <exception cref="ArgumentException">A property has a value that no port has.</exception>
    internal void Validate()
    {
        if (!SerialPortNames.IsValid(PortName))
        {
            throw Invalid(nameof(PortName), Shown(PortName), "1 to 64 letters, digits, '_', '-' or '#', such as COM3");
        }

        if (BaudRate < 1)
        {
            throw Invalid(nameof(BaudRate), BaudRate, "at least 1");
        }

        if (DataBits is < 5 or > 8)
        {
            throw Invalid(nameof(DataBits), DataBits, "from 5 to 8");
        }

        if (!Enum.IsDefined(Parity))
        {
            throw Invalid(nameof(Parity), Parity, "None, Odd, Even, Mark or Space");
        }

        if (!Enum.IsDefined(StopBits))
        {
            throw Invalid(nameof(StopBits), StopBits, "One, OnePointFive or Two");
        }

        if (!Enum.IsDefined(FlowControl))
        {
            throw Invalid(nameof(FlowControl), FlowControl, "None, RtsCts, XonXoff or DsrDtr");
        }
    }

    // What the port is set to, for a log and an error: "9600 baud, 8N1, no flow control".
    internal string Describe()
    {
        char parity = Parity switch
        {
            SerialParity.Odd => 'O',
            SerialParity.Even => 'E',
            SerialParity.Mark => 'M',
            SerialParity.Space => 'S',
            _ => 'N',
        };
        string stopBits = StopBits switch
        {
            SerialStopBits.OnePointFive => "1.5",
            SerialStopBits.Two => "2",
            _ => "1",
        };
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{BaudRate} baud, {DataBits}{parity}{stopBits}, {NameOf(FlowControl)}"
        );
    }

    internal static string NameOf(SerialFlowControl flowControl) =>
        flowControl switch
        {
            SerialFlowControl.RtsCts => "RTS/CTS flow control",
            SerialFlowControl.XonXoff => "XON/XOFF flow control",
            SerialFlowControl.DsrDtr => "DTR/DSR flow control",
            _ => "no flow control",
        };

    private static string Shown(string? text) =>
        text is null ? "null"
        : text.Length == 0 ? "empty"
        : RemoteText.Escape(text, maxLength: 256);

    private static ArgumentException Invalid(string property, object value, string rule) =>
        new(string.Create(CultureInfo.InvariantCulture, $"{property} is {value}; it must be {rule}."));
}
