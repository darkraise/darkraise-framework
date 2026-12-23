using System.Diagnostics.CodeAnalysis;
using System.Text;
using Darkraise.Remote.Ssh.Keys;

namespace Darkraise.Remote.Testing;

// The keys of the scripted server and of its user, the same in every run. ssh-keygen 10.6p2 made them for these tests; they
// are in use nowhere else and are no secret. All tests of a process share the objects, so nobody disposes of one.
[Experimental("DRREMOTE001")]
internal static class PeerKeys
{
    // The files of the user's keys, for a test that gives a client a key file.
    public const string Ed25519UserFile = """
        -----BEGIN OPENSSH PRIVATE KEY-----
        b3BlbnNzaC1rZXktdjEAAAAABG5vbmUAAAAEbm9uZQAAAAAAAAABAAAAMwAAAAtzc2gtZW
        QyNTUxOQAAACDcrgpblaX9/VAjZ8naddJdqSfyPohFBi3lQpv+wfRbzAAAAJhGAD/TRgA/
        0wAAAAtzc2gtZWQyNTUxOQAAACDcrgpblaX9/VAjZ8naddJdqSfyPohFBi3lQpv+wfRbzA
        AAAECern6SJVzXSrtJ/SL9LBVD1EE41p98vyjQHfccTV0tFNyuCluVpf39UCNnydp10l2p
        J/I+iEUGLeVCm/7B9FvMAAAAD2EgdGVzdCB1c2VyIGtleQECAwQFBg==
        -----END OPENSSH PRIVATE KEY-----

        """;

    public const string RsaUserFile = """
        -----BEGIN OPENSSH PRIVATE KEY-----
        b3BlbnNzaC1rZXktdjEAAAAABG5vbmUAAAAEbm9uZQAAAAAAAAABAAABFwAAAAdzc2gtcn
        NhAAAAAwEAAQAAAQEA1Pj5/mucdCggKNFikZk5lI8+wwW6zHfKSp0A6MPyrM/e3dFGNyrg
        CSRpZsdxHGVyKJ9u2puqcpk5MbObbPbBQj+hcFxyVbBv+NlnxCFbdRhwtwkOYtOgi+JNHI
        tYWKXnm8/ZFJ/KnoUf01X0CV1xVOUfH17uwjxsnB5PN/cKxVRX+aCPlamKQ5dCNHcr/Nkv
        pzNC4V4yn50DeoXmFNZbgqaV6z5ugzMcVS3d5jiEe+RLKribJFhpZLJFNDMWhgQxSQg4WX
        6u1+19UQx6iB55tahUdkEIiq85myMEPiDRpRATLiYsjZ37puXQ2H3TTupsEIgoTKmGRAzb
        22je9vK9vQAAA8g7r1GoO69RqAAAAAdzc2gtcnNhAAABAQDU+Pn+a5x0KCAo0WKRmTmUjz
        7DBbrMd8pKnQDow/Ksz97d0UY3KuAJJGlmx3EcZXIon27am6pymTkxs5ts9sFCP6FwXHJV
        sG/42WfEIVt1GHC3CQ5i06CL4k0ci1hYpeebz9kUn8qehR/TVfQJXXFU5R8fXu7CPGycHk
        839wrFVFf5oI+VqYpDl0I0dyv82S+nM0LhXjKfnQN6heYU1luCppXrPm6DMxxVLd3mOIR7
        5EsquJskWGlkskU0MxaGBDFJCDhZfq7X7X1RDHqIHnm1qFR2QQiKrzmbIwQ+INGlEBMuJi
        yNnfum5dDYfdNO6mwQiChMqYZEDNvbaN728r29AAAAAwEAAQAAAQAQfpMAFy4IGgZ5mtPn
        QmaBAMIj4Rj5VorCkhvcqzZrl3Ljm550TdwJoToPlYFHaXz4s/ZmNHm0Q/U3yfkO7KKFor
        96YBKT2+UkMRRWDp5SeJjcODWWxlywENAXlpw6S2kfem7N591NvzI6kDTlF8lcAZ3SNGxJ
        +1uPENLiWv4Iz84DBOx/eeEkIiGenJJprc27PxisBMSfz4AqHRCzj9wABGxDoRxfwJKnj3
        9MLKfIxO31voU4JdNoPb2BWwS4XkwmRiHWYGyCkGI+Z3CEghti/69soll8a0xLnp234Mun
        Eie7WekkPxDnj39hmg6xjXQ+GwAn3PycCa4gyCLhyeGJAAAAgDpGesHbX9k+vHDyAjCu4m
        Z2IIXCrVH0AKDlTw1fj0GW72vZWZRElAwG1Zex4Qyo5WTX/v/xqxrl4RbBtG/zwodGIT2q
        JkVYih25yzTnHThce3weACju9j7uGfVrLA5GF+6TAVAOFqwYyIWVbrKm29ijORKuqL0ebj
        2y3xSuFBRnAAAAgQD2Wl3Lrq2BqvPYaWSLhL3tTYE+mOMJICF0R/wtCIkCWbNOE/AeDpKz
        X5PJFv32+ZZJ3RFf0CzlFaCXT+4EsWhw94XSPwyfaz8e2aD6StFuN9X03T4C4OQ2v3tbKx
        eYeoF4ABYRob8TkrdCa28XiV56qf6aGsPsPi+hDkEHYlb/OQAAAIEA3U/6k/fPoafrVa6q
        7e0RqxP2vWCHiXLEOeRWkKE/twCOF48DKiTQgV0Ws/OIRs06o4WJht+PVtzctYpd2uYfEq
        OHdke5S0eqokNV6xctgKYUHtjcySBqoUTLAvbKjh6gRMhtaXRqWqzoHOo+FysnqVmQIwNM
        rm+DRNcNjockLqUAAAAPYSB0ZXN0IHVzZXIga2V5AQIDBA==
        -----END OPENSSH PRIVATE KEY-----

        """;

    private const string Ed25519HostFile = """
        -----BEGIN OPENSSH PRIVATE KEY-----
        b3BlbnNzaC1rZXktdjEAAAAABG5vbmUAAAAEbm9uZQAAAAAAAAABAAAAMwAAAAtzc2gtZW
        QyNTUxOQAAACBl0YCXWJy+uPmvEdai7+xQB3PGcHS7gpBlSrD9KhBy8QAAAJjWgqco1oKn
        KAAAAAtzc2gtZWQyNTUxOQAAACBl0YCXWJy+uPmvEdai7+xQB3PGcHS7gpBlSrD9KhBy8Q
        AAAEAmHXqp7CmUKJTwLNJ9HMhKh+7+ad44xXVEUdG/ztTzPmXRgJdYnL64+a8R1qLv7FAH
        c8ZwdLuCkGVKsP0qEHLxAAAAD2EgdGVzdCBob3N0IGtleQECAwQFBg==
        -----END OPENSSH PRIVATE KEY-----

        """;

    private const string EcdsaP256HostFile = """
        -----BEGIN OPENSSH PRIVATE KEY-----
        b3BlbnNzaC1rZXktdjEAAAAABG5vbmUAAAAEbm9uZQAAAAAAAAABAAAAaAAAABNlY2RzYS
        1zaGEyLW5pc3RwMjU2AAAACG5pc3RwMjU2AAAAQQSK9u+jCoS4rSD9KB6AwYiactbRinmd
        3qG+us5cum0kREpRKXsNWOKHUelzwWdhFI4GyI5ck1Q6h+3hFVGJy78NAAAAqCsg6KwrIO
        isAAAAE2VjZHNhLXNoYTItbmlzdHAyNTYAAAAIbmlzdHAyNTYAAABBBIr276MKhLitIP0o
        HoDBiJpy1tGKeZ3eob66zly6bSRESlEpew1Y4odR6XPBZ2EUjgbIjlyTVDqH7eEVUYnLvw
        0AAAAgaC/RpgzCLUBUkmMMMUfNyyq8cCNPBt1ZRc8mX1tLN08AAAAPYSB0ZXN0IGhvc3Qg
        a2V5AQ==
        -----END OPENSSH PRIVATE KEY-----

        """;

    private const string EcdsaP384HostFile = """
        -----BEGIN OPENSSH PRIVATE KEY-----
        b3BlbnNzaC1rZXktdjEAAAAABG5vbmUAAAAEbm9uZQAAAAAAAAABAAAAiAAAABNlY2RzYS
        1zaGEyLW5pc3RwMzg0AAAACG5pc3RwMzg0AAAAYQSXu7E+LCzATApUfeChiRcbe74qRtY1
        3KnT4bRIRdku97o/B1dvFFxjIb7vvFuv23Tsxt/djHMuYkhiRwAZKQPQ516wx5uS0K2zn+
        ZWA1JZdCfeQPKrAwLghDqHSZb98g4AAADYmZYHxpmWB8YAAAATZWNkc2Etc2hhMi1uaXN0
        cDM4NAAAAAhuaXN0cDM4NAAAAGEEl7uxPiwswEwKVH3goYkXG3u+KkbWNdyp0+G0SEXZLv
        e6PwdXbxRcYyG+77xbr9t07Mbf3YxzLmJIYkcAGSkD0OdesMebktCts5/mVgNSWXQn3kDy
        qwMC4IQ6h0mW/fIOAAAAMQDWDbiGvcMiU/7XcvEg1EYuNMkmgQqROGfwFOteCCdZI1uDVv
        s8vD4nr1urkORBXWEAAAAPYSB0ZXN0IGhvc3Qga2V5
        -----END OPENSSH PRIVATE KEY-----

        """;

    private const string EcdsaP521HostFile = """
        -----BEGIN OPENSSH PRIVATE KEY-----
        b3BlbnNzaC1rZXktdjEAAAAABG5vbmUAAAAEbm9uZQAAAAAAAAABAAAArAAAABNlY2RzYS
        1zaGEyLW5pc3RwNTIxAAAACG5pc3RwNTIxAAAAhQQARJUUKamWI2Yr3DVqaWJwFyi6gB0w
        Ic3mAfOXmQHNapaz2ojj2Aapnk3/45Fo0z0vYseqMLQEmvX7V+VXV0MAP9YBAybyx3QvSF
        8qi5+RWg1I5X9STvJ/bRnVkbngqpMQ9+9hEsbw0e0cniaD31esapzYCguAjarCtrMW3Nlw
        jhKJMoYAAAEQmRAeNpkQHjYAAAATZWNkc2Etc2hhMi1uaXN0cDUyMQAAAAhuaXN0cDUyMQ
        AAAIUEAESVFCmpliNmK9w1amlicBcouoAdMCHN5gHzl5kBzWqWs9qI49gGqZ5N/+ORaNM9
        L2LHqjC0BJr1+1flV1dDAD/WAQMm8sd0L0hfKoufkVoNSOV/Uk7yf20Z1ZG54KqTEPfvYR
        LG8NHtHJ4mg99XrGqc2AoLgI2qwrazFtzZcI4SiTKGAAAAQgC/O6xyj92qQqYnUrtnM2u9
        L38RNNvHEW78QLMrIKeGQThU9MFzNxppI0RVA7c0tCFt7KjFUi0FwJU61SwzvvtkcgAAAA
        9hIHRlc3QgaG9zdCBrZXkBAgM=
        -----END OPENSSH PRIVATE KEY-----

        """;

    private const string RsaHostFile = """
        -----BEGIN OPENSSH PRIVATE KEY-----
        b3BlbnNzaC1rZXktdjEAAAAABG5vbmUAAAAEbm9uZQAAAAAAAAABAAABFwAAAAdzc2gtcn
        NhAAAAAwEAAQAAAQEAoCnfMYeqqruEpRa6mamDJ2FAgIfxW3/je5kJ6Wv0wGEPoLrR4c+o
        aWGKH5dBGP0dk2zHjnWApk+/XZpBhZg48V3AifrNoRQTvYvjiMdr1R0FtGuJbjzhyof54q
        rSvgyS4+jaa2mdVtYTOhEv7EsJw+puM5J815F0sclQLlpGzlvGyJui5CMHLJ6rqXYNGbnX
        EpZaCQpAk60AwFnxDWnWG3mBBapsUInw2eadIm53kL9K6/IFgJkHWmh69OBvW9CRcIpEgf
        xPp82dYgymUWS2+cNCLE2wFzDHvyOG79UIEhnwe+6hLv4hglNx4DTB1wwT10LxFLxwWUQs
        0aCYvA3gOwAAA8gA3SY6AN0mOgAAAAdzc2gtcnNhAAABAQCgKd8xh6qqu4SlFrqZqYMnYU
        CAh/Fbf+N7mQnpa/TAYQ+gutHhz6hpYYofl0EY/R2TbMeOdYCmT79dmkGFmDjxXcCJ+s2h
        FBO9i+OIx2vVHQW0a4luPOHKh/niqtK+DJLj6NpraZ1W1hM6ES/sSwnD6m4zknzXkXSxyV
        AuWkbOW8bIm6LkIwcsnqupdg0ZudcSlloJCkCTrQDAWfENadYbeYEFqmxQifDZ5p0ibneQ
        v0rr8gWAmQdaaHr04G9b0JFwikSB/E+nzZ1iDKZRZLb5w0IsTbAXMMe/I4bv1QgSGfB77q
        Eu/iGCU3HgNMHXDBPXQvEUvHBZRCzRoJi8DeA7AAAAAwEAAQAAAQBNHCutXHxSC8rucpVv
        Qrn2vS9BUnHk1BsxF/q6K3QgJPrRrvA6b/BMoB3QXNGGFuLk5gPjtfW03IMtLQWrrKCJsF
        Hw/FOA4Doq0U1APobPiVQES5vUe7JXgITR2N1yi3ozCRoTibsrIhEKrVitwmjWrqjU4ouB
        e7G7oMkeL++UDL+T/HDVQSYoDzGjAqAN6KY+WLbjIDwpF0Lb+lkVPJ3byaIDgHSy6NvOOH
        Z++XqS2ytDglQBDmPX47kreWCV0turXMnaynqoYx9tp+UfX7DHFFlCBu3mqv8b2VNo+m1Z
        9TuM8UUycNyOK53uvfQM0MG2mEc0VBT+uod+YqbKXOz5AAAAgQDFGc4R0hwHmiePzb7BzW
        Q6A9BpYaF8pa0gpWJ/N97sCJ74J+YU1Vdos7/GuR88YNEe0UGVQ1F90at4vjff9kBRei7x
        EJWF5tjdFO7DdVZ1/syr+EU4QCEfvmjSTXXCZYa8Pfx+SVEkex0PkGYqIkWgCaNW478mCS
        zCnR550nLDHwAAAIEAzd/EqZ0dlkiBI8f0J9pckFp2jbnT/emP1xycvQPo0bgyhkZ3PCXt
        NvM4VRCjZgiGdgFuUIttbr8nG2buRY2bwsM/KvYoQdadyTOUTlTpEnXRjuJjnF/UArPavg
        Wf1SIQITCffs/sk/PKnSmkEskvl63K0xQjYdGsDdBdBeIN0zkAAACBAMco8a02TsNXqhhM
        gW/CoFhOIVqd5TNW73KgWZshULuwGow3UeuZxjd36/dm5DhGdd5JIgdfAdhV31/UJ8jhZS
        On0S5cU0szW4FN5zADW0n6qdD/RvCyoQaorYos0Qw7umYv2b5WujpRA0U0EKvZ6IVmfqNT
        cCRaNAkjzUH10csTAAAAD2EgdGVzdCBob3N0IGtleQECAw==
        -----END OPENSSH PRIVATE KEY-----

        """;

    private const string Rsa1024HostFile = """
        -----BEGIN OPENSSH PRIVATE KEY-----
        b3BlbnNzaC1rZXktdjEAAAAABG5vbmUAAAAEbm9uZQAAAAAAAAABAAAAlwAAAAdzc2gtcn
        NhAAAAAwEAAQAAAIEAoI/Ti2+81D+2P6NqZqPoFNqRYRRdRbPShDyON2NFFv/v4dLAqQqW
        1woPmYdWvJmA3KdTqUxqYNj8IqSdZwxr21Xv5JAAcsPoqaYdm1oIxfb4tPmNosI7cPhSpQ
        TttkxQOYgSWlCk2Ha3ATbCCATvBUKs0lP4ImyyNLp0hPoxs48AAAIQtuZUm7bmVJsAAAAH
        c3NoLXJzYQAAAIEAoI/Ti2+81D+2P6NqZqPoFNqRYRRdRbPShDyON2NFFv/v4dLAqQqW1w
        oPmYdWvJmA3KdTqUxqYNj8IqSdZwxr21Xv5JAAcsPoqaYdm1oIxfb4tPmNosI7cPhSpQTt
        tkxQOYgSWlCk2Ha3ATbCCATvBUKs0lP4ImyyNLp0hPoxs48AAAADAQABAAAAgC+rI7IVBW
        m6VKBGIvPAG8n9LgY1Zo+oGIr783kMNtniOFTCHkLRiwDi0sjQ/nZV2IUqBFOSBU8lfI3I
        c5bBgE+QrEhCtGFjBQHHuEqx2uRTqYP+1lAp6KkomOoR7Lg4o6HYsO+yMz7AxWWdu7SGBe
        l83S4PXLT16hFDtIhZPEzJAAAAQH8tp8TYf+BLSg8I7J9gSpfLjwnmgsXZSnQ2snd+eDFm
        OwyP1wK/vvgSfst/U4vY8iGxnveU7Xw01tcx0SvlL/sAAABBAMvs61OtwGZCTR3YCXNzK2
        wPy44iP+sC51VeOjtcMmGBnFPJ74HM3hA+heKGa01B1Cy0Wn/qbgeSF3IdepJhwSUAAABB
        AMmQIAX2TjiRUAKeqkd0CYeVRp7mTQKMxO7HYmUrH7hj+0mI3ozcaahSDr2k7q1ofb4jKg
        yDpEhMME+XoPQWBaMAAAAUYSB3ZWFrIHRlc3QgaG9zdCBrZXkBAgMEBQYH
        -----END OPENSSH PRIVATE KEY-----

        """;

    private const string OtherEd25519HostFile = """
        -----BEGIN OPENSSH PRIVATE KEY-----
        b3BlbnNzaC1rZXktdjEAAAAABG5vbmUAAAAEbm9uZQAAAAAAAAABAAAAMwAAAAtzc2gtZW
        QyNTUxOQAAACAzzJZT+CSIrdUjDFQhlH2S3aye047C3XBu+hEgq9aEXgAAAJhXSQgQV0kI
        EAAAAAtzc2gtZWQyNTUxOQAAACAzzJZT+CSIrdUjDFQhlH2S3aye047C3XBu+hEgq9aEXg
        AAAEDrMvmasg9POuPNz+i8Q+CI6Qocn1DdrI4YE06RVzpooDPMllP4JIit1SMMVCGUfZLd
        rJ7TjsLdcG76ESCr1oReAAAAFWFub3RoZXIgdGVzdCBob3N0IGtleQ==
        -----END OPENSSH PRIVATE KEY-----

        """;

    public static SshPrivateKey Ed25519Host { get; } = SshPrivateKey.Parse(Encoding.ASCII.GetBytes(Ed25519HostFile));

    public static SshPrivateKey EcdsaP256Host { get; } = SshPrivateKey.Parse(Encoding.ASCII.GetBytes(EcdsaP256HostFile));

    public static SshPrivateKey EcdsaP384Host { get; } = SshPrivateKey.Parse(Encoding.ASCII.GetBytes(EcdsaP384HostFile));

    public static SshPrivateKey EcdsaP521Host { get; } = SshPrivateKey.Parse(Encoding.ASCII.GetBytes(EcdsaP521HostFile));

    public static SshPrivateKey RsaHost { get; } = SshPrivateKey.Parse(Encoding.ASCII.GetBytes(RsaHostFile));

    // Weaker than a client may accept.
    public static SshPrivateKey Rsa1024Host { get; } = SshPrivateKey.Parse(Encoding.ASCII.GetBytes(Rsa1024HostFile));

    // What a host shows whose key was changed, or that is another host.
    public static SshPrivateKey OtherEd25519Host { get; } = SshPrivateKey.Parse(Encoding.ASCII.GetBytes(OtherEd25519HostFile));

    public static SshPrivateKey Ed25519User { get; } = SshPrivateKey.Parse(Encoding.ASCII.GetBytes(Ed25519UserFile));

    public static SshPrivateKey RsaUser { get; } = SshPrivateKey.Parse(Encoding.ASCII.GetBytes(RsaUserFile));
}
