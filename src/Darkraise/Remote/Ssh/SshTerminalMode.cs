using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh;

/// <summary>
/// A setting of a terminal that the server is asked to start with (RFC 4254 section 8). A server passes over those its system
/// does not have.
/// </summary>
/// <remarks>
/// The names are those of POSIX's <c>termios</c>. A special character, from <see cref="VIntr"/> to <see cref="VDiscard"/>, takes
/// the code of the character, or 255 for none. A speed takes bits per second. Every other setting takes 1 for on and 0 for off.
/// </remarks>
[Experimental("DRREMOTE001")]
public enum SshTerminalMode : byte
{
    /// <summary>The character that interrupts the program, usually Ctrl+C.</summary>
    VIntr = 1,

    /// <summary>The character that makes the program quit, usually Ctrl+\.</summary>
    VQuit = 2,

    /// <summary>The character that erases the one to the left of the cursor.</summary>
    VErase = 3,

    /// <summary>The character that erases the line.</summary>
    VKill = 4,

    /// <summary>The character that ends the input, usually Ctrl+D.</summary>
    VEof = 5,

    /// <summary>A character that ends a line, besides the carriage return and the line feed.</summary>
    VEol = 6,

    /// <summary>One more character that ends a line.</summary>
    VEol2 = 7,

    /// <summary>The character that lets paused output go on, usually Ctrl+Q.</summary>
    VStart = 8,

    /// <summary>The character that pauses the output, usually Ctrl+S.</summary>
    VStop = 9,

    /// <summary>The character that suspends the program, usually Ctrl+Z.</summary>
    VSusp = 10,

    /// <summary>The character that suspends the program once it reads its input.</summary>
    VDsusp = 11,

    /// <summary>The character that prints the line again.</summary>
    VReprint = 12,

    /// <summary>The character that erases a word.</summary>
    VWerase = 13,

    /// <summary>The character after which the next one is taken as it is, even when it is a special one.</summary>
    VLnext = 14,

    /// <summary>The character that throws away output that is waiting.</summary>
    VFlush = 15,

    /// <summary>The character that switches to another shell layer.</summary>
    VSwtch = 16,

    /// <summary>The character that prints a line about the system's load.</summary>
    VStatus = 17,

    /// <summary>The character that turns the discarding of output on and off.</summary>
    VDiscard = 18,

    /// <summary>Bytes with a wrong parity bit are ignored.</summary>
    IgnPar = 30,

    /// <summary>Bytes with a wrong parity bit are marked.</summary>
    ParMrk = 31,

    /// <summary>The parity of the input is checked.</summary>
    Inpck = 32,

    /// <summary>The eighth bit of the input is cleared.</summary>
    Istrip = 33,

    /// <summary>A line feed of the input becomes a carriage return.</summary>
    Inlcr = 34,

    /// <summary>A carriage return of the input is ignored.</summary>
    IgnCr = 35,

    /// <summary>A carriage return of the input becomes a line feed.</summary>
    Icrnl = 36,

    /// <summary>Capital letters of the input become small ones.</summary>
    Iuclc = 37,

    /// <summary><see cref="VStop"/> and <see cref="VStart"/> pause the output and let it go on.</summary>
    Ixon = 38,

    /// <summary>Any character lets paused output go on.</summary>
    Ixany = 39,

    /// <summary>The terminal pauses its input with the same two characters.</summary>
    Ixoff = 40,

    /// <summary>The bell rings when the input's queue is full.</summary>
    Imaxbel = 41,

    /// <summary>The input is UTF-8, so that erasing takes a whole character (RFC 8160).</summary>
    Iutf8 = 42,

    /// <summary>The characters that interrupt, quit and suspend send their signals.</summary>
    Isig = 50,

    /// <summary>The input is handed over a line at a time, and the line can be edited before.</summary>
    Icanon = 51,

    /// <summary>Capital letters are written as small ones with a backslash in front.</summary>
    Xcase = 52,

    /// <summary>The input is echoed.</summary>
    Echo = 53,

    /// <summary>Erasing a character removes it from the screen.</summary>
    EchoE = 54,

    /// <summary>Erasing the line starts a new one.</summary>
    EchoK = 55,

    /// <summary>A line feed is echoed even when <see cref="Echo"/> is off.</summary>
    EchoNl = 56,

    /// <summary>The queues are kept when a signal is sent.</summary>
    NoFlsh = 57,

    /// <summary>A job in the background that writes to the terminal is stopped.</summary>
    ToStop = 58,

    /// <summary>The extensions of the system are on.</summary>
    Iexten = 59,

    /// <summary>A control character is echoed as <c>^</c> and a letter.</summary>
    EchoCtl = 60,

    /// <summary>Erasing the line removes it from the screen.</summary>
    EchoKe = 61,

    /// <summary>Input that is waiting is printed again.</summary>
    Pendin = 62,

    /// <summary>The output is processed as the settings behind this one say.</summary>
    Opost = 70,

    /// <summary>Small letters of the output become capital ones.</summary>
    Olcuc = 71,

    /// <summary>A line feed of the output becomes a carriage return and a line feed.</summary>
    Onlcr = 72,

    /// <summary>A carriage return of the output becomes a line feed.</summary>
    Ocrnl = 73,

    /// <summary>No carriage return is written in the first column.</summary>
    Onocr = 74,

    /// <summary>A line feed of the output also returns to the first column.</summary>
    Onlret = 75,

    /// <summary>A character has seven bits.</summary>
    Cs7 = 90,

    /// <summary>A character has eight bits.</summary>
    Cs8 = 91,

    /// <summary>A parity bit is sent and expected.</summary>
    ParEnb = 92,

    /// <summary>The parity is odd, not even.</summary>
    ParOdd = 93,

    /// <summary>The speed of the input in bits per second.</summary>
    InputSpeed = 128,

    /// <summary>The speed of the output in bits per second.</summary>
    OutputSpeed = 129,
}
