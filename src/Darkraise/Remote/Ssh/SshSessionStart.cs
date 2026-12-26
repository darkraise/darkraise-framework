using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Darkraise.Remote.Ssh.Agent;
using Darkraise.Remote.Ssh.Channels;

namespace Darkraise.Remote.Ssh;

// What a session channel is to run, as the bodies of the requests that ask for it (RFC 4254 sections 6.2 to 6.5). Making one
// reads each value of the application's options once, checks it and encodes it, so a later change to the options changes nothing
// and every bad value is found before anything is sent. The text of a command and the value of a variable may hold a secret: no
// message of an exception shows them.
[Experimental("DRREMOTE001")]
internal sealed class SshSessionStart
{
    // The requests that carry the texts of an application.
    public const string Execute = "exec";
    public const string SetVariable = "env";
    public const string AskForTerminal = "pty-req";

    private const string MustBeSet = "is null; it must be set";

    // Ends the list of terminal modes (RFC 4254 section 8).
    private const byte EndOfModes = 0;

    private SshSessionStart(string request, string what, byte[] body)
    {
        Request = request;
        What = what;
        Body = body;
    }

    // The request that starts the program.
    public string Request { get; }

    // What that request asks for, in the words of the message for a server that refuses it.
    public string What { get; }

    public byte[] Body { get; }

    // The body of the pty-req, null when there is to be no terminal.
    public byte[]? Terminal { get; private init; }

    // The variables, each as its name for the log and the body of its env request.
    public IReadOnlyList<(string Name, byte[] Body)> Variables { get; private init; } = [];

    public SshErrorOutput ErrorOutput { get; private init; }

    // The agent that the program may use, null when none is forwarded.
    public SshAgentConnector? Agent { get; private init; }

    // What takes the output instead of a buffer, null for a buffer.
    public IRemoteByteSink? Sink { get; private init; }

    // SshCommandOptions.MaxOutputLength. It stands here because the options are read once.
    public int MaxOutputLength { get; private init; }

    // Whether the request runs a command line, which must not happen without the terminal it was to have.
    public bool RunsCommand => Request == Execute;

    public static SshSessionStart Shell(SshShellOptions options)
    {
        string? command = options.Command;
        (string request, string what, byte[] body) = command is null
            ? ("shell", "to start a shell", Array.Empty<byte>())
            : (Execute, "to run the command", TextOf(command, nameof(options.Command)));
        return new SshSessionStart(request, what, body)
        {
            ErrorOutput = SshErrorOutput.Merge,
            Agent = options.ForwardAgent,
            Terminal = TerminalOf(options.Terminal ?? throw Invalid(nameof(options.Terminal), MustBeSet)),
            Variables = VariablesOf(options.Environment),
        };
    }

    public static SshSessionStart Command(string command, SshCommandOptions options)
    {
        int maxOutputLength = options.MaxOutputLength;
        if (maxOutputLength < 0)
        {
            throw Invalid(
                nameof(options.MaxOutputLength),
                string.Create(CultureInfo.InvariantCulture, $"is {maxOutputLength}; it must be at least 0")
            );
        }

        return new SshSessionStart(Execute, "to run the command", TextOf(command, "The command"))
        {
            ErrorOutput = SshErrorOutput.Separate,
            Agent = options.ForwardAgent,
            Terminal = options.Terminal is { } terminal ? TerminalOf(terminal) : null,
            Variables = VariablesOf(options.Environment),
            MaxOutputLength = maxOutputLength,
        };
    }

    public static SshSessionStart Subsystem(string name, IRemoteByteSink? sink) =>
        new("subsystem", $"to start the subsystem {RemoteText.EscapeShort(name)}", TextOf(name, "The name of the subsystem"))
        {
            ErrorOutput = SshErrorOutput.Discard,
            Sink = sink,
        };

    // Whether one message can carry a request of these texts, with so many bytes beside them. When none can, opening the session
    // fails with an exception that names none of the texts.
    public static bool Fits(string request, int beside, params ReadOnlySpan<string> texts)
    {
        long length = beside;
        foreach (string text in texts)
        {
            length += sizeof(uint) + Encoding.UTF8.GetByteCount(text);
        }

        return SshChannelMessages.FitsRequest(request, length);
    }

    // uint32 columns, rows, width and height in pixels: the size as a pty-req and a window-change have it.
    public static void WriteSize(WireBuffer output, TerminalSize size)
    {
        output.WriteUInt32((uint)size.Columns);
        output.WriteUInt32((uint)size.Rows);
        output.WriteUInt32((uint)size.PixelWidth);
        output.WriteUInt32((uint)size.PixelHeight);
    }

    private static byte[] TerminalOf(SshTerminalOptions options)
    {
        const string TerminalType = $"{nameof(SshShellOptions.Terminal)}.{nameof(SshTerminalOptions.TerminalType)}";
        const string Size = $"{nameof(SshShellOptions.Terminal)}.{nameof(SshTerminalOptions.Size)}";
        const string Modes = $"{nameof(SshShellOptions.Terminal)}.{nameof(SshTerminalOptions.Modes)}";
        using var body = new WireBuffer();
        body.WriteBytes(TextOf(options.TerminalType ?? throw Invalid(TerminalType, MustBeSet), TerminalType));
        TerminalSize size = options.Size;
        if (size.Columns < 0 || size.Rows < 0 || size.PixelWidth < 0 || size.PixelHeight < 0)
        {
            throw Invalid(
                Size,
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"is {size.Columns} x {size.Rows}, {size.PixelWidth} x {size.PixelHeight} pixels; no number may be negative"
                )
            );
        }

        WriteSize(body, size);
        using var modes = new WireBuffer();
        foreach ((SshTerminalMode mode, uint value) in options.Modes ?? throw Invalid(Modes, MustBeSet))
        {
            if (!Enum.IsDefined(mode))
            {
                throw Invalid(Modes, $"holds {(byte)mode}, which is no mode of a terminal");
            }

            modes.WriteByte((byte)mode);
            modes.WriteUInt32(value);
        }

        modes.WriteByte(EndOfModes);
        body.WriteString(modes.Span);
        return body.Span.ToArray();
    }

    private static List<(string Name, byte[] Body)> VariablesOf(IReadOnlyDictionary<string, string> environment)
    {
        const string Property = nameof(SshShellOptions.Environment);
        var variables = new List<(string Name, byte[] Body)>();
        foreach ((string name, string value) in environment ?? throw Invalid(Property, MustBeSet))
        {
            if (string.IsNullOrEmpty(name) || name.Contains('='))
            {
                throw Invalid(Property, "holds a name that is empty or has a '=' in it, which no variable has");
            }

            string variable = $"{Property}[{RemoteText.EscapeShort(name)}]";
            using var body = new WireBuffer();
            body.WriteBytes(TextOf(name, variable));
            body.WriteBytes(TextOf(value ?? throw Invalid(variable, MustBeSet), variable));
            variables.Add((name, body.Span.ToArray()));
        }

        return variables;
    }

    // A text as the string of a request. U+0000 ends a text for the system of the host: what stands behind it would be lost, or,
    // as with OpenSSH, end the connection.
    private static byte[] TextOf(string text, string what)
    {
        if (text.Contains('\0'))
        {
            throw Invalid(what, "holds the character U+0000, which the host cannot take");
        }

        using var body = new WireBuffer();
        body.WriteText(text);
        return body.Span.ToArray();
    }

    private static ArgumentException Invalid(string what, string fault) => new($"{what} {fault}.");
}
