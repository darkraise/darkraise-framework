using System.Buffers.Binary;
using System.Text;

namespace Darkraise.Tests.Remote.Ssh.Authentication;

// What a server says in a login, written from the protocol text (RFC 4252, RFC 4256, and RFC 4253 section 10) and apart from
// the module's own messages. The numbers are the protocol's too.
internal static class LoginWire
{
    public static byte[] ServiceAccept => [6, .. Field("ssh-userauth")];

    public static byte[] Success => [52];

    // The request was refused, and these methods can go on.
    public static byte[] Failure(params string[] methods) => [51, .. Field(string.Join(',', methods)), 0];

    // The request was accepted, and one of these methods is wanted as well.
    public static byte[] Partial(params string[] methods) => [51, .. Field(string.Join(',', methods)), 1];

    public static byte[] Banner(string text) => [53, .. Field(text), .. Field("")];

    // The server would take the key that it was asked about.
    public static byte[] PublicKeyOk(LoginMessage query) => [60, .. Field(query.Algorithm), .. Field(query.Blob)];

    // The password has expired.
    public static byte[] PasswordChange(string prompt) => [60, .. Field(prompt), .. Field("")];

    public static byte[] Questions(string name, string instruction, params (string Text, bool Echo)[] prompts) =>
        [
            60,
            .. Field(name),
            .. Field(instruction),
            .. Field(""),
            .. Number((uint)prompts.Length),
            .. prompts.SelectMany(prompt => (byte[])[.. Field(prompt.Text), prompt.Echo ? (byte)1 : (byte)0]),
        ];

    // The data types of RFC 4251 section 5. A string there is its length and its bytes, whether they are text or not.
    public static byte[] Field(string value) => Field(Encoding.UTF8.GetBytes(value));

    public static byte[] Field(ReadOnlySpan<byte> value) => [.. Number((uint)value.Length), .. value];

    public static byte[] Number(uint value)
    {
        byte[] bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        return bytes;
    }
}
