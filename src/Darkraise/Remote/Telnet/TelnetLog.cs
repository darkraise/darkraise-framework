using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Darkraise.Logging;

namespace Darkraise.Remote.Telnet;

// What a Telnet session logs beside the lines that every terminal has: at Debug what the two sides negotiate, each change of the
// mode and each size, at Trace the commands that have no option, and as a warning a callback that threw. A line is built only
// when its level is on. It names an option and says how long a sub-negotiation was; what stood in one, in the session or in a
// variable is in no line.
[Experimental("DRREMOTE001")]
internal static class TelnetLog
{
    public static void Exchanged(TerminalDialer dialer, List<TelnetEvent> events)
    {
        foreach (TelnetEvent exchanged in events)
        {
            LogLevel level = HasOption(exchanged.Command) ? LogLevel.Debug : LogLevel.Trace;
            if (RemoteDiagnostics.IsEnabled(dialer.Logger, level))
            {
                string direction = exchanged.Sent ? "Sent to" : "Received from";
                RemoteDiagnostics.Log(dialer.Logger, level, $"{direction} {dialer.Endpoint}: {Describe(exchanged)}.");
            }
        }
    }

    // A break or a command that the application asked for.
    public static void Sent(TerminalDialer dialer, byte command)
    {
        if (RemoteDiagnostics.IsEnabled(dialer.Logger, LogLevel.Trace))
        {
            RemoteDiagnostics.Log(dialer.Logger, LogLevel.Trace, $"Sent to {dialer.Endpoint}: {NameOf(command)}.");
        }
    }

    public static void Resized(TerminalDialer dialer, TerminalSize size)
    {
        if (RemoteDiagnostics.IsEnabled(dialer.Logger, LogLevel.Debug))
        {
            string message = string.Create(
                CultureInfo.InvariantCulture,
                $"The terminal of the session with {dialer.Endpoint} is now {size.Columns} x {size.Rows}."
            );
            RemoteDiagnostics.Log(dialer.Logger, LogLevel.Debug, message);
        }
    }

    public static void ModeChanged(TerminalDialer dialer, TelnetMode mode)
    {
        if (RemoteDiagnostics.IsEnabled(dialer.Logger, LogLevel.Debug))
        {
            string echo = mode.ServerEchoes ? "the server echoes" : "the server does not echo";
            string unit = mode.CharacterAtATime ? "a key at a time" : "a line at a time";
            string toServer = mode.BinaryToServer ? "binary" : "text";
            string toClient = mode.BinaryToClient ? "binary" : "text";
            RemoteDiagnostics.Log(
                dialer.Logger,
                LogLevel.Debug,
                $"The mode of the session with {dialer.Endpoint} is now:"
                    + $" {echo}, {unit}, {toServer} to the server, {toClient} to the client."
            );
        }
    }

    public static void ModeChangedThrew(TerminalDialer dialer, Exception error)
    {
        if (RemoteDiagnostics.IsEnabled(dialer.Logger, LogLevel.Warning))
        {
            RemoteDiagnostics.Log(
                dialer.Logger,
                LogLevel.Warning,
                $"The callback {nameof(TelnetTerminalOptions.ModeChanged)} of the session with {dialer.Endpoint} threw."
                    + " The session goes on.",
                error
            );
        }
    }

    private static bool HasOption(byte command) => command is >= TelnetCodes.Sb and <= TelnetCodes.Dont;

    private static string Describe(TelnetEvent exchanged)
    {
        string command = NameOf(exchanged.Command);
        if (!HasOption(exchanged.Command))
        {
            return command;
        }

        string option = TelnetCodes.NameOf(exchanged.Option);
        return exchanged.Command == TelnetCodes.Sb
            ? string.Create(CultureInfo.InvariantCulture, $"{command} {option} of length {exchanged.Length}")
            : $"{command} {option}";
    }

    // The command's name, else its number: a server may send one that no standard has.
    private static string NameOf(byte command) =>
        command switch
        {
            TelnetCodes.Se => "SE",
            TelnetCodes.Nop => "NOP",
            TelnetCodes.Dm => "DM",
            TelnetCodes.Brk => "BRK",
            TelnetCodes.Ip => "IP",
            TelnetCodes.Ao => "AO",
            TelnetCodes.Ayt => "AYT",
            TelnetCodes.Ec => "EC",
            TelnetCodes.El => "EL",
            TelnetCodes.Ga => "GA",
            TelnetCodes.Sb => "SB",
            TelnetCodes.Will => "WILL",
            TelnetCodes.Wont => "WONT",
            TelnetCodes.Do => "DO",
            TelnetCodes.Dont => "DONT",
            _ => command.ToString(CultureInfo.InvariantCulture),
        };
}
