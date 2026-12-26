using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Ssh.Keys;

/// <summary>Why a key or a certificate could not be read.</summary>
/// <remarks>A later version may add members, so a <c>switch</c> over them has a default arm.</remarks>
[Experimental("DRREMOTE001")]
public enum SshKeyError
{
    /// <summary>
    /// It is no key or certificate, or a damaged one, or one written in another way than the one its format allows.
    /// </summary>
    Malformed,

    /// <summary>It is of a format, a type or a cipher that this module does not have. The message names it.</summary>
    Unsupported,

    /// <summary>The file is encrypted and the passphrase does not open it.</summary>
    WrongPassphrase,

    /// <summary>The file is encrypted and no passphrase was given.</summary>
    PassphraseRequired,

    /// <summary>It passes a limit: of <see cref="RemoteLimits"/>, or the longest RSA key this module takes.</summary>
    TooLarge,

    /// <summary>It is a sound RSA key of fewer than 1,024 bits. Nothing here takes one: a longer key has to be made.</summary>
    TooSmall,
}
