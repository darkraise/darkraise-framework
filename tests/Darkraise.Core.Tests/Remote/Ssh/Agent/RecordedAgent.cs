using System.Buffers.Binary;
using System.Text;

namespace Darkraise.Tests.Remote.Ssh.Agent;

// What ssh-agent of OpenSSH 10.6p2 answered to the requests of a script, byte for byte without the lengths in front. It held
// three key pairs made for this and thrown away since, and a certificate for the first. The signatures are over DataToSign.
internal static class RecordedAgent
{
    public const int Ed25519 = 0;
    public const int Ecdsa = 1;
    public const int Rsa = 2;

    public static readonly byte[] DataToSign = "data to sign"u8.ToArray();

    // As `ssh-add -l` showed them, the certificate left out: it shows a certificate by the key inside it.
    public static readonly string[] Fingerprints =
    [
        "SHA256:2usyr3mqz6FX62kQrHEIAoNNyIjsO858U90Iwiy2pVU",
        "SHA256:1+a/SceDvGehd9U8YsDnbrXMdqvjRc+V97zBXtYdnPc",
        "SHA256:jYPF/jP9Go5az6M0fYw3vZOJp3oS0qDetVqRDX7Bzf4",
    ];

    public static readonly byte[] KeyList = Convert.FromBase64String(
        """
        DAAAAAQAAAAzAAAAC3NzaC1lZDI1NTE5AAAAIOPNwLwBJLJaNV6/N86FMCRI54ChbP/+CSbYqGLG0qZQAAAAE2VkMjU1MTkgb2YgdGhlIHRlc3QA
        AABoAAAAE2VjZHNhLXNoYTItbmlzdHAyNTYAAAAIbmlzdHAyNTYAAABBBBJOwWTXPa2ya2KQvERLKzI9SwSMUsNyKEFpUYWp2HxrP5A6/4isVYyT
        KMYo7ZwnoyMQeJkgbjwbogAhdfyc7sIAAAARZWNkc2Egb2YgdGhlIHRlc3QAAAEXAAAAB3NzaC1yc2EAAAADAQABAAABAQDGg1oJOyCbDc0eXqMm
        Iavn11fE2Gly0YxqmjVvxV3KYhIOjUeTkgC0gQIqy3L1lskbUBhKHM4Ux0s5/sT5xjuNMYUwmvpXlKG0UCJ3GSf+unMtWwyy1CJ+sbW+Mi/HzrWm
        /fcNUucxo6EKsBUA3LXSrTMbaRT3moovTYzNb3yoxlhEfQiYYiNc3/3TnKiu5AMy8WyJr5MvrY+Ewodzvu1q/mPO9dFD+cX3+5+6h/CKj5MMjTH5
        WJXSqPtRduR8lVPEMac98PZSQnqtVjCV2QQllF3LalkuauxVv7wb2KMU5dY9iaoM6CWP/bBuKoZAD0pyZKFEhEWjQJsuf+sTu5V7AAAAD3JzYSBv
        ZiB0aGUgdGVzdAAAAbsAAAAgc3NoLWVkMjU1MTktY2VydC12MDFAb3BlbnNzaC5jb20AAAAgoUhSLUcpNke/xcxZXMOwdw/G73mIofrOVs1sqF9x
        /D4AAAAg483AvAEkslo1Xr83zoUwJEjngKFs//4JJtioYsbSplAAAAAAAAAAAAAAAAEAAAAHdGVzdC1pZAAAAAgAAAAEdXNlcgAAAAAAAAAA////
        //////8AAAAAAAAAggAAABVwZXJtaXQtWDExLWZvcndhcmRpbmcAAAAAAAAAF3Blcm1pdC1hZ2VudC1mb3J3YXJkaW5nAAAAAAAAABZwZXJtaXQt
        cG9ydC1mb3J3YXJkaW5nAAAAAAAAAApwZXJtaXQtcHR5AAAAAAAAAA5wZXJtaXQtdXNlci1yYwAAAAAAAAAAAAAAMwAAAAtzc2gtZWQyNTUxOQAA
        ACA0WEoAhKZE9Mr3FQC1bvHH9atsi9bYTO0DDmMvgv5w7wAAAFMAAAALc3NoLWVkMjU1MTkAAABAAVvK5Hk8x+GDZ02FV81HXTHHx+IRxQqYtTHS
        7hLXwc2mSjXN3RXBuKblWcF/UaR4XrR7OEEV9WkbeixzL8xVCwAAABNlZDI1NTE5IG9mIHRoZSB0ZXN0
        """
    );

    // The key that signed, the flags of the request, and the answer. An RSA key signs with SHA-1 when no flag is set.
    private static readonly (int Key, uint Flags, byte[] Answer)[] Signatures =
    [
        (
            Ed25519,
            0,
            Convert.FromBase64String(
                """
                DgAAAFMAAAALc3NoLWVkMjU1MTkAAABADtdJDmkAQFaefrfO5DTn25aVlNIyr81qr5vuN9DJJ+gjrzrWfB9HIvvpki81t94dv5BJtlhGPASTdKZ6
                oJuuDw==
                """
            )
        ),
        (
            Ecdsa,
            0,
            Convert.FromBase64String(
                """
                DgAAAGMAAAATZWNkc2Etc2hhMi1uaXN0cDI1NgAAAEgAAAAgFkqbxIEk4sIFi1/I6vtG9ID4bl2cP4hTWFqa1+FNTDkAAAAgIya2Kf8mdypK0WWK
                XVCQlR1Qcv1GDfS3NdKQ0ar+zbI=
                """
            )
        ),
        (
            Rsa,
            0,
            Convert.FromBase64String(
                """
                DgAAAQ8AAAAHc3NoLXJzYQAAAQBq3zxgtvgpbOygpFVfuwZt8LyInf0QmrUCo1hM3WuFsm4U+6RVvxioJIwEBg+lxPUMZNIX5o6wXrKBlUx2JX6u
                WHvIYVKZJADAY/BYaREG809kxRXXJkZ3bahSgGMgX1+u9kAfQ158c/DDRLK6Zb9g4hUBof03uj6zQGGJRTs9SFbCEbvf/UaeWs1yDOIyAnHKplE1
                ECS5BJxJAvD3idPx5YjgiTHhdc8gPFQN7uPCTSs/162qWeSYQonLWJT4MgFQePCNp8mq1yJAK4saBUNylvvl939A0pcgmzx9eo3eFjwQo+F0LOcx
                jqBWPvbuf328axYGPxHBoe1xokcSQLaV
                """
            )
        ),
        (
            Rsa,
            2,
            Convert.FromBase64String(
                """
                DgAAARQAAAAMcnNhLXNoYTItMjU2AAABADro7oMO7M6K44TLlRxtGDZJ3xT6tpUch5Zb4EpBwkY8vJvuwTo99oM4vEjwxb2so91cLTCfXNdvI4d5
                p3tKfI0mTah9VCf14KWfs9k8mpzD6OmAgdCQBX7YZoEMabq+iS1rbpp05zsH4oZPk4p9lsqq5bL7Ua0+DQDTIMWV1B/3LF63bR/J7iPW9+A2g8Op
                6FJxcYjE7qze02xNYbXPDzChmw+yZRiaSt7L+klHF2EEBrdEBOkDvE5ZNEitdZvH0hLW76HocLsm3sXB7K1kv74ioEF/+PuloGVOc6kotvHiZMY0
                cx7mCaYWBnicL5n4VY8Q3hL5S2Eebb1lKyQsI4c=
                """
            )
        ),
        (
            Rsa,
            4,
            Convert.FromBase64String(
                """
                DgAAARQAAAAMcnNhLXNoYTItNTEyAAABAJPCviPyahMtrFk3o7lT8QwqEyhHNhkdUtam6aX8d8bs62EeKriWwKmOfOS73DPNfnNUTMad7u1alVAy
                zfJvZtnHosO9Kvm10GBOy8F2pKi0zhKWo6Z2juZ9BrVB9N5/O1m5b7sSZHWRSVLGd7lJf3WA4n6m+maIrQVOF+oiB3jc5C6FQtwfaBTHGRXzPc5s
                l0vaX61pwne8aAWLVQLiCyHMiqMReOU4wCzhdwiUSrqPLhT/TwrHDTWAQYUgCT6D7mv0ReWbc6g+cHFsWDTo1w16/y6Ypb6gTtiSfk4gJNmuLkp9
                dfHOav0/3DRuWl6D08pN7WYBZBuxampvrE1FteY=
                """
            )
        ),
    ];

    // The recorded answer to a request without its length. To anything the script did not ask, an agent says no.
    public static byte[] Answer(byte[] request)
    {
        if (request is [11])
        {
            return KeyList;
        }

        foreach ((int key, uint flags, byte[] answer) in Signatures)
        {
            if (request.AsSpan().SequenceEqual(SignRequest(KeyBlob(key), DataToSign, flags)))
            {
                return answer;
            }
        }

        return [5];
    }

    // Only the signature blob, which stands behind the type and its own length.
    public static byte[] Signature(int key, uint flags) =>
        Signatures.Single(signature => signature.Key == key && signature.Flags == flags).Answer[5..];

    // The key's encoding as the list holds it.
    public static byte[] KeyBlob(int key)
    {
        // The list starts with its type and its count, and each key has a comment behind it.
        ReadOnlySpan<byte> rest = KeyList.AsSpan(5);
        for (int skipped = 0; skipped < 2 * key; skipped++)
        {
            rest = rest[(4 + BinaryPrimitives.ReadInt32BigEndian(rest))..];
        }

        return rest.Slice(4, BinaryPrimitives.ReadInt32BigEndian(rest)).ToArray();
    }

    public static byte[] SignRequest(byte[] blob, byte[] data, uint flags) =>
        [13, .. Field(blob), .. Field(data), .. Number(flags)];

    // A message as it goes over the wire.
    public static byte[] Message(byte[] body) => Field(body);

    // An SSH string: its length in four bytes, the highest first, and its bytes.
    public static byte[] Field(ReadOnlySpan<byte> value) => [.. Number((uint)value.Length), .. value];

    public static byte[] Field(string value) => Field(Encoding.UTF8.GetBytes(value));

    public static byte[] Number(uint value)
    {
        byte[] bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        return bytes;
    }
}
