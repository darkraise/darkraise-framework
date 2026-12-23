using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.Text;

namespace Darkraise.Remote.Telnet;

// The client's half of the Telnet protocol (RFC 854): it takes the commands out of what the server sends, answers them, and
// puts what this side sends into the protocol's form. One thread at a time uses it, but for Mode, which any thread may read.
//
// An option has two sides, what the server does and what this side does, and each has a state of its own. This is the method
// of RFC 1143 without the states of a client that asks to end an option, which this one never does. What holds already is not
// answered, nor is the answer to an offer, so no exchange goes on without end.
[Experimental("DRREMOTE001")]
internal sealed class TelnetSession : ITerminalCodec
{
    private const byte Nul = 0;
    private const byte LineFeed = (byte)'\n';
    private const byte CarriageReturn = (byte)'\r';

    // The first byte of the data where one side asks and the other answers: TTYPE, TSPEED and NEW-ENVIRON.
    private const byte Is = 0;
    private const byte Send = 1;

    // What divides the data of NEW-ENVIRON (RFC 1572).
    private const byte Var = 0;
    private const byte Value = 1;
    private const byte Esc = 2;
    private const byte UserVar = 3;

    // What a name consists of that a server gets back although the application gave no such variable.
    private static readonly SearchValues<byte> NameLetters = SearchValues.Create(
        "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789_"u8
    );

    private readonly TelnetSettings _settings;
    private readonly byte[] _terminalType;
    private readonly Variable[] _environment;

    // By the option's number. One that neither Allows nor Performs names stays off for good.
    private readonly Side[] _theirs = new Side[256];
    private readonly Side[] _ours = new Side[256];

    // What the sub-negotiation under way holds so far: its option, then its data, a doubled 255 as one.
    private readonly WireBuffer _content = new();

    // The name a server asks for, while its request is answered.
    private readonly WireBuffer _name = new(64);

    // The terminal has checked it: each number of cells fits the 16 bits that NAWS has for it.
    private TerminalSize _size;

    // Where the last read ended. It may have cut the stream at any byte.
    private Reading _reading;
    private byte _verb;
    private bool _followsReturn;

    private volatile Agreed _agreed;

    public TelnetSession(TelnetSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings;
        _size = settings.Size;
        // The case has no meaning (RFC 1091 section 5), and the clients that servers know send capitals.
        _terminalType = Encoding.ASCII.GetBytes(settings.TerminalType.ToUpperInvariant());
        _environment = [.. settings.Environment.Select(variable => new Variable(variable.Key, variable.Value))];
    }

    // What the next byte is a part of.
    private enum Reading : byte
    {
        Text,
        Command,
        Option,
        Content,
        CommandInContent,
    }

    private enum Side : byte
    {
        Off,
        Offered,
        On,
    }

    // The mode in one int, which no thread sees half changed.
    [Flags]
    private enum Agreed
    {
        None = 0,
        ServerEchoes = 1,
        CharacterAtATime = 2,
        BinaryToServer = 4,
        BinaryToClient = 8,
    }

    public TelnetMode Mode
    {
        get
        {
            Agreed agreed = _agreed;
            return new TelnetMode
            {
                ServerEchoes = (agreed & Agreed.ServerEchoes) != 0,
                CharacterAtATime = (agreed & Agreed.CharacterAtATime) != 0,
                BinaryToServer = (agreed & Agreed.BinaryToServer) != 0,
                BinaryToClient = (agreed & Agreed.BinaryToClient) != 0,
            };
        }
    }

    public RemoteProtocolException? Breach { get; private set; }

    public long Answers { get; private set; }

    // For the log, null without one. Start and Decode add each command they read or wrote, and nothing else touches the list,
    // so whoever calls the two may empty it between calls.
    public List<TelnetEvent>? Events { get; init; }

    // The offers, which go out before anything else: where neither side begins, some servers never negotiate.
    public void Start(WireBuffer output)
    {
        ArgumentNullException.ThrowIfNull(output);
        if (!_settings.OfferOptions)
        {
            return;
        }

        Offer(TelnetCodes.Do, TelnetCodes.Sga, output);
        Offer(TelnetCodes.Will, TelnetCodes.Sga, output);
        Offer(TelnetCodes.Do, TelnetCodes.Echo, output);
        Offer(TelnetCodes.Will, TelnetCodes.Naws, output);
        Offer(TelnetCodes.Will, TelnetCodes.Ttype, output);
        Offer(TelnetCodes.Will, TelnetCodes.Tspeed, output);
        if (Performs(TelnetCodes.NewEnviron))
        {
            Offer(TelnetCodes.Will, TelnetCodes.NewEnviron, output);
        }

        if (_settings.RequestBinary)
        {
            Offer(TelnetCodes.Will, TelnetCodes.Binary, output);
            Offer(TelnetCodes.Do, TelnetCodes.Binary, output);
        }
    }

    public int Decode(Span<byte> data, WireBuffer output)
    {
        ArgumentNullException.ThrowIfNull(output);
        // Where the next byte of text goes. It never passes `position`, since a byte of text takes at least one of `data`.
        int length = 0;
        int position = 0;
        while (position < data.Length)
        {
            Span<byte> rest = data[position..];
            byte next = rest[0];
            switch (_reading)
            {
                case Reading.Text when next == TelnetCodes.Iac:
                    _reading = Reading.Command;
                    position++;
                    break;

                case Reading.Text when next == Nul:
                    // In text a return alone comes as CR NUL (RFC 854), also when a command or the end of a read divides the two.
                    if (!_followsReturn || _theirs[TelnetCodes.Binary] == Side.On)
                    {
                        data[length++] = Nul;
                    }

                    _followsReturn = false;
                    position++;
                    break;

                case Reading.Text:
                    int textEnd = rest.IndexOfAny(TelnetCodes.Iac, Nul);
                    Span<byte> text = textEnd < 0 ? rest : rest[..textEnd];
                    _followsReturn = text[^1] == CarriageReturn;
                    text.CopyTo(data[length..]);
                    length += text.Length;
                    position += text.Length;
                    break;

                case Reading.Command when next == TelnetCodes.Iac:
                    data[length++] = TelnetCodes.Iac;
                    _followsReturn = false;
                    _reading = Reading.Text;
                    position++;
                    break;

                case Reading.Command:
                    ReadCommand(next);
                    position++;
                    break;

                case Reading.Option:
                    Events?.Add(new TelnetEvent(Sent: false, _verb, next, Length: 0));
                    Negotiate(_verb, next, output);
                    _reading = Reading.Text;
                    position++;
                    break;

                case Reading.Content when next == TelnetCodes.Iac:
                    _reading = Reading.CommandInContent;
                    position++;
                    break;

                case Reading.Content:
                    int contentEnd = rest.IndexOf(TelnetCodes.Iac);
                    Span<byte> content = contentEnd < 0 ? rest : rest[..contentEnd];
                    if (!TryGather(content))
                    {
                        return length;
                    }

                    position += content.Length;
                    break;

                case Reading.CommandInContent when next == TelnetCodes.Iac:
                    if (!TryGather([TelnetCodes.Iac]))
                    {
                        return length;
                    }

                    _reading = Reading.Content;
                    position++;
                    break;

                case Reading.CommandInContent when next == TelnetCodes.Se:
                    AnswerContent(output);
                    _reading = Reading.Text;
                    position++;
                    break;

                default:
                    // Any other command ends the content too, and its byte is read once more, as that command.
                    AnswerContent(output);
                    _reading = Reading.Command;
                    break;
            }
        }

        return length;
    }

    // A 255 goes out twice. In text, a return goes out as a line end, CR LF, or, where the settings say so, as a return alone,
    // CR NUL. A line feed that follows none stays one.
    public int Encode(ReadOnlySpan<byte> data, WireBuffer output, int limit)
    {
        ArgumentNullException.ThrowIfNull(output);
        bool isBinary = _ours[TelnetCodes.Binary] == Side.On;
        int taken = 0;
        while (taken < data.Length && output.Length < limit)
        {
            ReadOnlySpan<byte> rest = data[taken..];

            // No more is searched than there is room for, because a long write comes back with its rest again and again.
            ReadOnlySpan<byte> room = rest[..Math.Min(rest.Length, limit - output.Length)];
            int plain = isBinary ? room.IndexOf(TelnetCodes.Iac) : room.IndexOfAny(TelnetCodes.Iac, CarriageReturn);
            if (plain != 0)
            {
                ReadOnlySpan<byte> text = plain < 0 ? room : room[..plain];
                output.WriteBytes(text);
                taken += text.Length;
            }
            else if (rest[0] == TelnetCodes.Iac)
            {
                WriteDoubled(TelnetCodes.Iac, output);
                taken++;
            }
            else
            {
                bool isLineEnd = rest.Length > 1 && rest[1] == LineFeed;
                output.WriteByte(CarriageReturn);
                output.WriteByte(isLineEnd || _settings.LineFeedAfterReturn ? LineFeed : Nul);
                taken += isLineEnd ? 2 : 1;
            }
        }

        return taken;
    }

    // While the server wants no sizes, the size is kept for when it does.
    public void Resize(TerminalSize size, WireBuffer output)
    {
        ArgumentNullException.ThrowIfNull(output);
        _size = size;
        if (_ours[TelnetCodes.Naws] == Side.On)
        {
            WriteSize(output);
        }
    }

    [SuppressMessage(
        "Performance",
        "CA1822:Mark members as static",
        Justification = "A caller writes to a session, and which of its writes need its state is the session's affair."
    )]
    public void Command(byte code, WireBuffer output)
    {
        ArgumentNullException.ThrowIfNull(output);
        output.WriteBytes([TelnetCodes.Iac, code]);
    }

    public void Dispose()
    {
        _content.Dispose();
        _name.Dispose();
    }

    // What the server may do. Every other option it offers is refused.
    private static bool Allows(byte option) => option is TelnetCodes.Sga or TelnetCodes.Echo or TelnetCodes.Binary;

    // What this side does when it is asked. Never ECHO: when both ends echo, it never ends.
    private bool Performs(byte option) =>
        option is TelnetCodes.Sga or TelnetCodes.Naws or TelnetCodes.Ttype or TelnetCodes.Tspeed or TelnetCodes.Binary
        || (option == TelnetCodes.NewEnviron && _environment.Length > 0);

    private void Offer(byte verb, byte option, WireBuffer output)
    {
        (verb == TelnetCodes.Do ? _theirs : _ours)[option] = Side.Offered;
        output.WriteBytes([TelnetCodes.Iac, verb, option]);
        Events?.Add(new TelnetEvent(Sent: true, verb, option, Length: 0));
    }

    // The byte behind an IAC, when it is not a second one.
    private void ReadCommand(byte command)
    {
        switch (command)
        {
            case TelnetCodes.Will:
            case TelnetCodes.Wont:
            case TelnetCodes.Do:
            case TelnetCodes.Dont:
                _verb = command;
                _reading = Reading.Option;
                break;

            case TelnetCodes.Sb:
                _content.Reset();
                _reading = Reading.Content;
                break;

            default:
                // Nothing else asks for an answer, and a number that is no command is dropped like one. A data mark means
                // something only among TCP's urgent data, which a stream does not show, and is no operation elsewhere.
                Events?.Add(new TelnetEvent(Sent: false, command, Option: 0, Length: 0));
                _reading = Reading.Text;
                break;
        }
    }

    private void Negotiate(byte verb, byte option, WireBuffer output)
    {
        // WILL and WONT speak of what the server does, DO and DONT of what this side does.
        bool isServers = verb is TelnetCodes.Will or TelnetCodes.Wont;
        bool isRequest = verb is TelnetCodes.Will or TelnetCodes.Do;
        ref Side side = ref (isServers ? _theirs : _ours)[option];
        Side before = side;
        bool isAgreed = before != Side.Off || (isServers ? Allows(option) : Performs(option));
        side = isRequest && isAgreed ? Side.On : Side.Off;

        // What is off is asked for, or what is on is ended. An offer has its answer with this, and gets none in return. A
        // request that is refused is refused again each time it comes, because a server may wait for every answer.
        if (before == (isRequest ? Side.Off : Side.On))
        {
            byte consent = isServers ? TelnetCodes.Do : TelnetCodes.Will;
            byte refusal = isServers ? TelnetCodes.Dont : TelnetCodes.Wont;
            byte answer = side == Side.On ? consent : refusal;
            output.WriteBytes([TelnetCodes.Iac, answer, option]);
            CountAnswer(answer, option, length: 0);
        }

        // Right behind the consent and in one piece with it, because BusyBox takes a size only when all of it comes at once.
        if (option == TelnetCodes.Naws && side == Side.On && before != Side.On)
        {
            WriteSize(output);
            CountAnswer(TelnetCodes.Sb, option, length: 4);
        }

        _agreed =
            (_theirs[TelnetCodes.Echo] == Side.On ? Agreed.ServerEchoes : Agreed.None)
            | (_theirs[TelnetCodes.Sga] == Side.On ? Agreed.CharacterAtATime : Agreed.None)
            | (_ours[TelnetCodes.Binary] == Side.On ? Agreed.BinaryToServer : Agreed.None)
            | (_theirs[TelnetCodes.Binary] == Side.On ? Agreed.BinaryToClient : Agreed.None);
    }

    // False: with these bytes the content would be longer than the limit.
    private bool TryGather(ReadOnlySpan<byte> bytes)
    {
        int limit = _settings.MaxSubnegotiationLength;
        if (bytes.Length > limit - _content.Length)
        {
            Breach = RemoteProtocolException.Exceeds(nameof(RemoteLimits.MaxSubnegotiationLength), limit, _settings.Endpoint);
            return false;
        }

        _content.WriteBytes(bytes);
        return true;
    }

    // The content is whole. It counts when this side does what the option is about, or has offered it, and the server asks.
    private void AnswerContent(WireBuffer output)
    {
        ReadOnlySpan<byte> content = _content.Span;
        if (content.IsEmpty)
        {
            return;
        }

        byte option = content[0];
        Events?.Add(new TelnetEvent(Sent: false, TelnetCodes.Sb, option, content.Length - 1));
        if (_ours[option] == Side.Off || content.Length < 2 || content[1] != Send)
        {
            return;
        }

        switch (option)
        {
            case TelnetCodes.Ttype:
                // The same at every request, which tells the server that the list of types ends there (RFC 1091 section 6).
                AnswerWith(_terminalType, option, output);
                break;

            case TelnetCodes.Tspeed:
                AnswerWith("38400,38400"u8, option, output);
                break;

            case TelnetCodes.NewEnviron:
                AnswerEnvironment(content[2..], output);
                break;
        }
    }

    // A text in US-ASCII, so there is no 255 in it to double.
    private void AnswerWith(ReadOnlySpan<byte> ascii, byte option, WireBuffer output)
    {
        output.WriteBytes([TelnetCodes.Iac, TelnetCodes.Sb, option, Is]);
        output.WriteBytes(ascii);
        output.WriteBytes([TelnetCodes.Iac, TelnetCodes.Se]);
        CountAnswer(TelnetCodes.Sb, option, sizeof(byte) + ascii.Length);
    }

    // The request is a run of types, each with the name behind it up to the next type, or without one for every variable of the
    // type; an empty one is for every variable. A variable of the application's stands in an answer once, so a server that
    // repeats a name gets no more than the request and the environment hold together.
    private void AnswerEnvironment(ReadOnlySpan<byte> request, WireBuffer output)
    {
        output.WriteBytes([TelnetCodes.Iac, TelnetCodes.Sb, TelnetCodes.NewEnviron]);
        int start = output.Length;
        output.WriteByte(Is);
        if (request.IsEmpty)
        {
            WriteVariables(Var, output);
            WriteVariables(UserVar, output);
        }

        int position = 0;
        while (position < request.Length)
        {
            byte type = request[position++];
            if (!IsType(type))
            {
                // In front of the first type, for a name ends where the next one begins. An ESC takes the byte behind it along.
                position += type == Esc ? 1 : 0;
                continue;
            }

            _name.Reset();
            while (position < request.Length && !IsType(request[position]))
            {
                // Behind an ESC any byte belongs to the name.
                if (request[position] == Esc && ++position == request.Length)
                {
                    break;
                }

                _name.WriteByte(request[position++]);
            }

            if (_name.Length == 0)
            {
                WriteVariables(type, output);
            }
            else if (Find(_name.Span) is { } variable)
            {
                WriteVariable(variable, type, output);
            }
            else if (!_name.Span.ContainsAnyExcept(NameLetters))
            {
                // A name without a value says that there is no such variable.
                output.WriteByte(type);
                output.WriteBytes(_name.Span);
            }

            // Any other name gets no answer, although RFC 1572 wants one for each. What asks may be a text that is only shown, a
            // file or a message, where the far end is no Telnet server and lets a 255 through. Its shell reads the answer as
            // something typed, and a return in the name would run what stands before it.
        }

        CountAnswer(TelnetCodes.Sb, TelnetCodes.NewEnviron, output.Length - start);
        output.WriteBytes([TelnetCodes.Iac, TelnetCodes.Se]);

        static bool IsType(byte value) => value is Var or UserVar;
    }

    private void WriteVariables(byte type, WireBuffer output)
    {
        foreach (Variable variable in _environment)
        {
            if (variable.Type == type)
            {
                WriteVariable(variable, type, output);
            }
        }
    }

    // With the type the server asked for, which may be the other one.
    private void WriteVariable(Variable variable, byte type, WireBuffer output)
    {
        if (variable.LastAnswer != Answers)
        {
            variable.LastAnswer = Answers;
            output.WriteByte(type);
            output.WriteBytes(variable.NameAndValue);
        }
    }

    private Variable? Find(ReadOnlySpan<byte> name)
    {
        foreach (Variable variable in _environment)
        {
            if (name.SequenceEqual(variable.Name))
            {
                return variable;
            }
        }

        return null;
    }

    // One command more that Decode has written.
    private void CountAnswer(byte command, byte option, int length)
    {
        Answers++;
        Events?.Add(new TelnetEvent(Sent: true, command, option, length));
    }

    private void WriteSize(WireBuffer output)
    {
        output.WriteBytes([TelnetCodes.Iac, TelnetCodes.Sb, TelnetCodes.Naws]);
        WriteCells(_size.Columns, output);
        WriteCells(_size.Rows, output);
        output.WriteBytes([TelnetCodes.Iac, TelnetCodes.Se]);
    }

    private static void WriteCells(int count, WireBuffer output)
    {
        WriteDoubled((byte)(count >> 8), output);
        WriteDoubled((byte)count, output);
    }

    // A name or a value: an ESC goes before each byte that would divide it. There is no 255 in UTF-8 to double.
    private static void WriteEscaped(string text, WireBuffer output)
    {
        foreach (byte value in Encoding.UTF8.GetBytes(text))
        {
            if (value <= UserVar)
            {
                output.WriteByte(Esc);
            }

            output.WriteByte(value);
        }
    }

    // In data and in a content alike, 255 stands twice.
    private static void WriteDoubled(byte value, WireBuffer output)
    {
        output.WriteByte(value);
        if (value == TelnetCodes.Iac)
        {
            output.WriteByte(value);
        }
    }

    // A variable of the application's, encoded when the session is made, so that an answer only copies it.
    private sealed class Variable
    {
        public Variable(string name, string value)
        {
            Type = name is "USER" or "JOB" or "ACCT" or "PRINTER" or "SYSTEMTYPE" or "DISPLAY" ? Var : UserVar;
            Name = Encoding.UTF8.GetBytes(name);
            using var encoded = new WireBuffer();
            WriteEscaped(name, encoded);
            encoded.WriteByte(Value);
            WriteEscaped(value, encoded);
            NameAndValue = encoded.Span.ToArray();
        }

        // The well-known names of RFC 1572 section 5 are of type VAR, all others of type USERVAR.
        public byte Type { get; }

        public byte[] Name { get; }

        // As they stand behind a type in an answer.
        public byte[] NameAndValue { get; }

        // How many answers went before the one it last stood in; -1 before the first.
        public long LastAnswer { get; set; } = -1;
    }
}
