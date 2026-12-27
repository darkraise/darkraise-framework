using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace Darkraise.Tests.Remote.Ssh.Authentication;

// A message of the client in a login, taken apart by the protocol text. One that is not whole, or goes on behind its last
// field, fails the test. ToString says it in a few words, so that a test can compare all that a login has said.
internal sealed class LoginMessage
{
    private const string HostBound = "publickey-hostbound-v00@openssh.com";

    private int _position = 1;

    public LoginMessage(byte[] payload)
    {
        Payload = payload;
        switch (Number)
        {
            case 5:
                Service = Text();
                break;
            case 50:
                User = Text();
                Service = Text();
                Method = Text();
                ReadRequest();
                break;
            case 61:
                Secrets = [.. Enumerable.Range(0, (int)UInt32()).Select(_ => Text())];
                break;
            default:
                Assert.Fail($"The client sent message {Number.ToString(CultureInfo.InvariantCulture)} in its login.");
                break;
        }

        Assert.Equal(payload.Length, _position);
    }

    public byte[] Payload { get; }

    public byte Number => Payload[0];

    public string Service { get; } = "";

    public string User { get; } = "";

    public string Method { get; } = "";

    // The boolean in a request: it is signed, or it changes the password.
    public bool IsFlagged { get; private set; }

    public string Algorithm { get; private set; } = "";

    public byte[] Blob { get; private set; } = [];

    public byte[] Signature { get; private set; } = [];

    // The host's key in a request that names it, as section 3.1 of OpenSSH's PROTOCOL has it.
    public byte[] HostKey { get; private set; } = [];

    // The part of a signed request that the signature covers, behind the session's id.
    public byte[] SignedPart { get; private set; } = [];

    // The password, or the old one and the new one, or the answers of keyboard-interactive.
    public string[] Secrets { get; private set; } = [];

    public override string ToString() =>
        Number switch
        {
            5 => $"service {Service}",
            61 => $"answer {string.Join('|', Secrets)}",
            _ => Method switch
            {
                "password" => $"password {string.Join(" > ", Secrets)}",
                "publickey" => $"{(IsFlagged ? "sign" : "query")} {LoginKeys.NameOf(Blob)} {Algorithm}",
                HostBound => $"{(IsFlagged ? "host-bound sign" : "host-bound query")} {LoginKeys.NameOf(Blob)} {Algorithm}",
                "keyboard-interactive" => "interactive",
                _ => Method,
            },
        };

    private void ReadRequest()
    {
        switch (Method)
        {
            case "password":
                IsFlagged = Boolean();
                Secrets = IsFlagged ? [Text(), Text()] : [Text()];
                break;
            case "publickey" or HostBound:
                IsFlagged = Boolean();
                Algorithm = Text();
                Blob = Field().ToArray();
                if (Method == HostBound)
                {
                    HostKey = Field().ToArray();
                }

                if (IsFlagged)
                {
                    SignedPart = Payload[.._position];
                    Signature = Field().ToArray();
                }

                break;
            case "keyboard-interactive":
                // The language, which is deprecated, and the submethods.
                Assert.Equal("", Text());
                Assert.Equal("", Text());
                break;
            default:
                break;
        }
    }

    private bool Boolean() => Bytes(1)[0] != 0;

    private uint UInt32() => BinaryPrimitives.ReadUInt32BigEndian(Bytes(4));

    private string Text() => Encoding.UTF8.GetString(Field());

    private ReadOnlySpan<byte> Field() => Bytes((int)UInt32());

    private ReadOnlySpan<byte> Bytes(int count)
    {
        ReadOnlySpan<byte> bytes = Payload.AsSpan(_position, count);
        _position += count;
        return bytes;
    }
}
