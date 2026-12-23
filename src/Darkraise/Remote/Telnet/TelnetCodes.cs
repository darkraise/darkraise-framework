using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Darkraise.Remote.Telnet;

// The numbers of the protocol: the commands of RFC 854, which follow an IAC, and the options this side negotiates or can name
// in a log line.
[Experimental("DRREMOTE001")]
internal static class TelnetCodes
{
    public const byte Se = 240;
    public const byte Nop = 241;
    public const byte Dm = 242;
    public const byte Brk = 243;
    public const byte Ip = 244;
    public const byte Ao = 245;
    public const byte Ayt = 246;
    public const byte Ec = 247;
    public const byte El = 248;
    public const byte Ga = 249;
    public const byte Sb = 250;
    public const byte Will = 251;
    public const byte Wont = 252;
    public const byte Do = 253;
    public const byte Dont = 254;
    public const byte Iac = 255;

    // RFC 856, 857, 858, 1091, 1073, 1079 and 1572.
    public const byte Binary = 0;
    public const byte Echo = 1;
    public const byte Sga = 3;
    public const byte Ttype = 24;
    public const byte Naws = 31;
    public const byte Tspeed = 32;
    public const byte NewEnviron = 39;

    // Refused like every option that is not named here, but servers ask for them, so a log line names them.
    public const byte Status = 5;
    public const byte Tm = 6;
    public const byte Lflow = 33;
    public const byte Linemode = 34;
    public const byte Xdisploc = 35;
    public const byte OldEnviron = 36;
    public const byte Authentication = 37;
    public const byte Encrypt = 38;

    // The option's name, else its number.
    public static string NameOf(byte option) =>
        option switch
        {
            Binary => "BINARY",
            Echo => "ECHO",
            Sga => "SGA",
            Status => "STATUS",
            Tm => "TM",
            Ttype => "TTYPE",
            Naws => "NAWS",
            Tspeed => "TSPEED",
            Lflow => "LFLOW",
            Linemode => "LINEMODE",
            Xdisploc => "XDISPLOC",
            OldEnviron => "OLD-ENVIRON",
            Authentication => "AUTHENTICATION",
            Encrypt => "ENCRYPT",
            NewEnviron => "NEW-ENVIRON",
            _ => option.ToString(CultureInfo.InvariantCulture),
        };
}
