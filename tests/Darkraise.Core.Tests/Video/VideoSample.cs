using System.Security.Cryptography;
using Darkraise.IO;
using Darkraise.Media;
using Darkraise.Video;

namespace Darkraise.Tests.Video;

/// <summary>Clips of 50 x 38 pixels that FFmpeg 7.1 writes with libvpx from its test pictures, and the MD5 of the frames it decodes.</summary>
internal sealed record VideoSample(string Codec, byte[] File, string[] Sums)
{
    /// <summary>Two groups of six pictures, and pictures that are not shown.</summary>
    internal static VideoSample Vp8 { get; } =
        Create(
            "VP8",
            "REtJRgAAIABWUDgwMgAmAAoAAAABAAAADAAAAAAAAABPBAAAAAAAAAAAAABwHQCdASoyACYAAccIhYWIhYSIAgICDpyt+A/hn+wH+A5/bXftf+4/"
                + "8l3SQpXQL9V/HT+m8AD/kf1V/GDgA/of/cP6T7AP9g80D3Af0g4AH+Mfz30IP7v/T/hV/Uf+7f1X4Ev5R/G/vN4wHWgc8J109Q8lF83/Fj8YNQD/"
                + "CPx0/LXLUPsg3gH3Cf6z+PHuf/Of8lyAP8I/qv8a/Y32RP3j+ify//Tf4z2p/CH+J/KX6CP43/Hf6f/Wf2b/n////932A9Rv+nXFDcWUtEKuomQ/"
                + "OFFst5c2SgwTA/UR9O8Q/9h44upepLbtB16MpUnIDE6wufDoAP7/+CzJ/FIK+vbkvEc//0FmJ9frASX1B4VUJwDfZ6lWdOxdHtBURqzEjFJx/8Fy"
                + "X84qDEe7TSnKWNT76DuqNE/bqYQggDJKpC+c9Eb6/aqHWVDc//+wg3L+lk8uZjNx2mDr9YXyjfPm+5ERcmOPh+w1/bwTziF/HVM/0KiEEXbWMQ//"
                + "/6YGVCibMHM6zh0QqXc6+/zZo9xSzJDl1hMv1+//5/LmMjeFbQosSg853YfbE+///7KiS1HJictXEVnIA//i0AD2yejtKIgLa9lWcpWq2Gh1kqkS"
                + "UbRei89opyYP6pGdCvzM8vWhziZvf3GYf6/+Oi5aE9RYOTr3B0C/C51tn+NRagxNRTV8hyTrLBW44EyFWLkAToF3P/bhhhBiP0gJTrlf/9rQ6PCl"
                + "7pjjWZ3PQGMPWcps+ERL7jQO02Ao5UR2NDqGjsjrMlsChVo5hANJf96/+cHPSwIU2t+3/euEbdwSPq5fYuGX+zuZWbKPSt6f45pIxBo2uB7Pojny"
                + "hkT+THOfNnZ1x1UDHs5FJ+umgbzo1Pn/rg1F39iaCsfFgDGdv7oAJiwjxS1ObJD/eMO61/uygPPHDd1+U7PQF6PqUvIf/BSJjKXqA+d3NZfME9TW"
                + "sm5DiLD36X3MBdrYF9WDRwEEeRmH+OYXAxeko5+69gr5XSqPS2z0hJteKki95/7/IgomH2MLJI/h+wKvck/hPWNHAmebG7k9DdOdOk1+VoJzuajR"
                + "2sjyfyM0zG55ZlWTTTFvkce3L0wY6XHWV3/E5hXWzU8QPw4km5K6LQwmni2rHpnKeGZBxeNN8y6HNwi/K800HbaagASTBgLlplRxHaxBMun9CV3F"
                + "eQuoydu+C2B8jI7rOtPHTo5PNq7tFE0R7Us9Omh/kh7m1zmWwdxieTCSdT3MfJ3SS3DplnZK0USboC1Y0nsg7pevU1mlpUjX8koIkdn+ZBbGu3+2"
                + "7d8UwtyP7/3T7/vrJsxUmCfmQUZovdiwvYBrGsGYQiC23kSPhCATlUuOMw1jCGM9Xhb4lRKPm6NbQdj4L417z3wlf3yWtSL9ylMZV//2DLxw8p4b"
                + "//uDLxw8p56XIJBZujW0AL47k3bzKnmgpunmVIWMpySu6CC/bw17b9K9CEAeFClEd0UBGt3YADsAAAABAAAAAAAAAJECAAIQEAAYCc/3PsY90n4g"
                + "Caz7qG+AzC8IarXbhPE4izeeZzlktXSkcTZnNbGlTUsYWgEyFLRKGIQgsQAAAAIAAAAAAAAA0QIABBAQABgNFDEQsAcX88gElH2ambTOTP5dWqit"
                + "dj2R8N6XirHXKygmwpOIxgj5Q1xpvLu1NChtWnwMrSCZe5pmzzoH9///bqH2KvXctI/QHLv1jRfcZIhX+6ZsSaqivhfvlV8yH/7lN91yH2r7zKYp"
                + "aDi/Vkm//72founwWDUPa7ndylIwJj+NZbel6WP5Bg5/pnHX4JsApvxCgzdsjUq3pmdKBpn97gN4XSV5/ZUwIQAAAAMAAAAAAAAAEQIABBAQABgA"
                + "JEAr9+gOu28H2MnolzH/dPCoCddVCWsgjAAAAAQAAAAAAAAAkQIABBAQABgEp/De1ZeAuQifQT4inICuhRwX0+qskNNu+/AgnftaxTMe6K5qJQpH"
                + "inITyYf/4hv/ltxS8RYHMXTX78eYRM98GNxtEc4T/WH7ADVwN3ozR4aJDP9qb/em/9trC3q8G4OR7myZ/1YO2GzLVZP2hvnieERotVzMEtMPDRz8"
                + "B9SWebTpN6CBAAAABQAAAAAAAADRAgAEEBAAGASYG/AdLADhARLNcF/O+nMAQgzf5dqPB1F0Dh4purLoQN9/JbjRD/kvSh5SiCwEEZXguF2GXiWc"
                + "2PE7knkM53Fw+xh9t8LDqq/tSnE33JSzNwe38E/ypeysftqI7B2FzoH2d5hWTPBckT/sYYBXAzPpYhdJewWlTABJBAAABgAAAAAAAAAQHgCdASoy"
                + "ACYAAUcIhYWIhYSIAgICDpyt+A/hn+yv9u5/bXftf+4/8l3SQpXRZ9Y/Hr+X9AD7gP+Q/U/8cuAD+iH93/pPsA/2b0Af7N7gP6G8AD/DP5x6Ev+r"
                + "/qvwj/pb/bP6B8CP8R/kX3ocYDrN+dM6++kuST+bfir/Af1a1BH8Y/HP8wMtk+yDeAfcJ/p/45e5/8c/wHIA/wH+p/wH9kvYs/eP6B/K/9X/lfaP"
                + "8E/4n8nvoI/jv8d/pn9U/Zf+hf///3/YD1F36W8UNxZS0Qq6iZD84UW4A3a64/YoIej1O8Q/9h44upepLbtB16MpUnIDE6wufDoA/v/UCPWIXnpB"
                + "UIrBh//9BZiiadk3BJiQuoXvukVx5Kv+x7e3peium9GZnCxyMAuo6UNIlhn4HRVUR3hHjcvrRHoui0bQ/ugRaVvMPxeGqMdf//ZYDnLP33DD2hs8"
                + "jnU6T/9gmeScvF7OyrFsoP9Kj3BUkBrnhXBmqejn77nUcXP//7O6BHuLE4il1JlkJ5cl4820dnQ7nJvcB0WCI+bOyuI4Lweb+Fo0dL2riUHldn//"
                + "+BCrvgEZVC1TQW3Avs7U92yNXtk4uE9E4JpZYMdFmLekokRX2FosCxuc9BVCiDv7zhngDKoVuIs7UAvd1/3fr7/77G6G9GqTeuPHAz9IKeK/A65Y"
                + "nh5/vYf1d0Er+aq5z33uCfY6f4od7N0Q9sk0j1RW/jIFSkNtZvrha70L/eRfM/hn2JX8x9ViC8EUr/Tq8I5HZnDDvZxGaTAsmR2/9rf9tluN7s5h"
                + "Ck/9rV1QkRQrrD6K8R0P4dvvyLcXcnn+i74KsZqPyo1gdIEzHaVHyXW/XDAphRekz36G4rAg4KRr1eDhs2Rh/2Tb8RcTewp1qeFKArM0yXMlH941"
                + "0tPr9RmHZN/i4poh/ijmrBVHu0ceS3vwrxcoNDCuix5jKPUFJoI3RM/r0i8FqFue0jAQRm96f9TLyrmy+3m27D121LKFdVyKFkTzfWQzkwHD56NE"
                + "s7zlIXZt77AwcSDBxDLoqz7IIrl7M81sw/ajdGAqNzVrNWLHsGKjZSUQjBLn9kXs8wKnMgwYuXHWV3/FBB4WhgPDnw4Y7U6cs6RQf1fSTVyoTxjm"
                + "/7DUYHJxg18+V1WRJ3//1F4l5Ibt+3MLLBax5c/45QO7wRtT9XQixuqcaCoNMD9jumqll7h2pcKJYp5yqgAqKxkV4hHny/EbD2Ub0Qk/Q7yxrXWV"
                + "E7cuU0nwFQtjOcOlhSysxuDkjdwEryGEtWcrGB+DLatay5/DPsPYiZP7zpyVkBbSSDG+HC/0HCOqgoxy8ESfbDWBvSbYawOAWHyxBI0gM9ga2nHu"
                + "VAipwAEhGn2qoDvTVaNT0ZqEHj4v/9waa2HlOAf/9waa2HlOZ3REUWZUjSAKEKj8rgXqfn1JT8pxLmWAZYoVcPlLMRB+shwCgN7u9ruxCjTgAJAA"
                + "AAAHAAAAAAAAAPEDAAMQEAAYDOr5bL1BP+nkP/+WX/0/8ZKoEsnNhrEYsIA8Pi0WgQQCxAjeuIZNzu/7SVXqJDLUxuJV1vvRCoANNFqOFvkX/+fy"
                + "bcX/AvR9J80iecEoDjEa5NwwWoMyuj96Sif0o2KHFMUNVoyiOYfnC4y1CkH9yiRhFAGZjWhCBfh3qnCLY4J5KNBKSLwaAF0AAAAIAAAAAAAAADEC"
                + "AAMQEAAYAcDMI0A1l+St1CtUGgcEZea0H1uDur1vKhQA5qLJyyW/pjrG5fxoff9kEWDq7ljv3iKXeMo+cmwDUwSpxDu2r9E0Urh55R2YVtm0Dh/e"
                + "c/oDJEMPAFgAAAAJAAAAAAAAAHECAAMQEAAYBBgIhIDYhXOjAxCJOAAXJayfTLV2k8umPy7ov5NEvQiwMEh/75pPdykKOWSh/oxI7ZeGBx53nxx/"
                + "BqAE6k/k06wCZg78dD9vxO4R9dI7GACiAAAACgAAAAAAAAARBAADEBAAGAdsBwAMz/+wN+/6+/szN6QM3s9OLCDUXOKJ4BaWe1Fz+msqminQzMXL"
                + "jw1e3s/85reF6flNWo0/XJWXIPelmpFIuOtM1cddYQpW1EpcWpJ4Qb/0wrxtOle1TE/GfSEUjeBg85xp34p5dUE/ANIL08u+Mg5Ndh9lRLmGvUe8"
                + "5O1o8O7FkJRgJ/wAuEXNBXV+R7cdZWuC6WsoAACGAAAACwAAAAAAAABxAgADEBAAGAHaAiKiM/MA4xHuWVIAEb2aIl/jodNhg42+17Qwi5WyTKEV"
                + "GuNgF+qKrnP46Izhe0EF5D/lGubq62klg/p8MNyBYRGNdd+rgT+7r5drcAfCF7mjhOh89JQugdvoIIQMJ108Z8RdzojG9NgZQCOHg/YlUHymCkWM"
                + "3QN0Bu4JgA==",
            "1cb43b41bc2b172f202eb292f538bd46",
            "1ffa061dbfa3dc67bd4faefe227915d4",
            "447601251dfc0497ffb6f8d89db232be",
            "de96a9847b32a6dad74532756902c555",
            "890b6bb313134e979422e1d9f06aa129",
            "42dc72960168936b086950a5d8bd28d2",
            "1b46b82d9c416dde3b86ac5eac8cc957",
            "62249acc7a72fbdbefd6f83a4817ada1",
            "a776ef6e4c1afe5adfd64b9c11fe2ceb",
            "b767712097ed21897e2313fb5b5d5bfc",
            "3cd41a1c8671d774ad0204906c3490fa",
            "7dafe5b88bcf6997df5641ffd0ecc484"
        );

    /// <summary>Four pictures with the simple filters of the first profile.</summary>
    internal static VideoSample Vp8Simple { get; } =
        Create(
            "VP8",
            "REtJRgAAIABWUDgwMgAmAAoAAAABAAAABAAAAAAAAABPBAAAAAAAAAAAAAByHQCdASoyACYAEEcIhYWIhYSIAgICDpyt+A/hn+wH+A5/bXftf+4/"
                + "8l3SQpXQL9V/HT+m8AD/kf1V/GDgA/of/cP6T7AP9g80D3Af0g4AH+Mfz30IP7v/T/hV/Uf+7f1X4Ev5R/G/vN4wHWgc8J109Q8lF83/Fj8YNQD/"
                + "CPx0/LXLUPsg3gH3Cf6z+PHuf/Of8lyAP8I/qv8a/Y32RP3j+ify//Tf4z2p/CH+J/KX6CP43/Hf6f/Wf2b/n////932A9Rv+nXFDcWUtEKuomQ/"
                + "OFFst5c2SgwTA/UR9O8Q/9h44upepLbtB16MpUnIDE6wufDoAP7/+CzJ/FIK+vbkvEc//0FmJ9frASX1B4VUJwDfZ6lWdOxdHtBURqzEjFJx/8Fy"
                + "X84qDEe7TSnKWNT76DuqNE/bqYQggDJKpC+c9Eb6/aqHWVDc//+wg3L+lk8uZjNx2mDr9YXyjfPm+5ERcmOPh+w1/bwTziF/HVM/0KiEEXbWMQ//"
                + "/6YGVCibMHM6zh0QqXc6+/zZo9xSzJDl1hMv1+//5/LmMjeFbQosSg853YfbE+///7KiS1HJictXEVnIA//i0AD2yejtKIgLa9lWcpWq2Gh1kqkS"
                + "UbRei89opyYP6pGdCvzM8vWhziZvf3GYf6/+Oi5aE9RYOTr3B0C/C51tn+NRagxNRTV8hyTrLBW44EyFWLkAToF3P/bhhhBiP0gJTrlf/9rQ6PCl"
                + "7pjjWZ3PQGMPWcps+ERL7jQO02Ao5UR2NDqGjsjrMlsChVo5hANJf96/+cHPSwIU2t+3/euEbdwSPq5fYuGX+zuZWbKPSt6f45pIxBo2uB7Pojny"
                + "hkT+THOfNnZ1x1UDHs5FJ+umgbzo1Pn/rg1F39iaCsfFgDGdv7oAJiwjxS1ObJD/eMO61/uygPPHDd1+U7PQF6PqUvIf/BSJjKXqA+d3NZfME9TW"
                + "sm5DiLD36X3MBdrYF9WDRwEEeRmH+OYXAxeko5+69gr5XSqPS2z0hJteKki95/7/IgomH2MLJI/h+wKvck/hPWNHAmebG7k9DdOdOk1+VoJzuajR"
                + "2sjyfyM0zG55ZlWTTTFvkce3L0wY6XHWV3/E5hXWzU8QPw4km5K6LQwmni2rHpnKeGZBxeNN8y6HNwi/K800HbaagASTBgLlplRxHaxBMun9CV3F"
                + "eQuoydu+C2B8jI7rOtPHTo5PNq7tFE0R7Us9Omh/kh7m1zmWwdxieTCSdT3MfJ3SS3DplnZK0USboC1Y0nsg7pevU1mlpUjX8koIkdn+ZBbGu3+2"
                + "7d8UwtyP7/3T7/vrJsxUmCfmQUZovdiwvYBrGsGYQiC23kSPhCATlUuOMw1jCGM9Xhb4lRKPm6NbQdj4L417z3wlf3yWtSL9ylMZV//2DLxw8p4b"
                + "//uDLxw8p56XIJBZujW0AL47k3bzKnmgpunmVIWMpySu6CC/bw17b9K9CEAeFClEd0UBGt3YAEAAAAABAAAAAAAAAPMCAEAQEAAe0WRf/EAv/8NU"
                + "K/8ABNgL3VDozEb+SxBLmdqHwI98IALGCwzhLHR+Zlw+Pa45mcg4/DL85LAK4cCuAAAAAgAAAAAAAACTAgBEEBAAGA0FMQFL/ORBMj9mKBk1PP5d"
                + "W7GyRHsj4b0vEOS5C1HZZoJxGMEfJ8wz01/KQnDa90Gn4F43RCv0wMn//bqH2KvXctI/QHLv1jRfcaYQr/dM2JNVRXw075VfMh/+5Tfdch9q+8ym"
                + "KWg4v1ZJv/+9n6Lp8Fg1D2u53cpT9GjfxrLb0vSx/T+Dn+mcdfgmwCm/EKDN2yNSremZvPw36FKlz0lUaowOgAAkAAAAAwAAAAAAAAATAgBAEBAA"
                + "GAAiMC3v6A8ZKPdAx+1N6iBBD/SUzVChFBJF9AA=",
            "c03b340f4e9500b80518d10fbf6144c0",
            "afeb02c07d674a293fcbd2777a0ce4ec",
            "03cd0ac92b7c4cc76f8fc3cd5c1ea55c",
            "0c980eb74140798faed92967e6131d79"
        );

    /// <summary>Two groups of six pictures.</summary>
    internal static VideoSample Vp9 { get; } =
        Create(
            "VP9",
            "REtJRgAAIABWUDkwMgAmAAoAAAABAAAADAAAAAAAAABNAgAAAAAAAAAAAACCSYNCAAMQAlYSOCQcGMYAASB8sHq5d5ZzIH13q+m4osdgAAB/w9h0"
                + "TItr/qJeq7LPTYcwO3EGaR4kP3dXt4HSepNzLpsVUoZK3dbZ7ZVV56uPot8plsV6GoVcgERK9NC2CvbtXTe66vt7EiALH73jRLT7NcbT6cOGbKP1"
                + "s3dqoNEdZXv49CbpY6jwGPvf5KLoLwZ7svbfGfgrpa8/9D/ZnsmzlP0KGB7ByTgaA/BTjfGR1zuyRAzNHNugJdBJI4u5flflFQtx94v0Zyy/kuGd"
                + "hbkt/MDCpdhxf8iSjLfV4F0XjjwrFjkAB543PF5Kx/JSTu4fWshNLOYdK6j+OH+3KooROMeBfrQEIr8elMqTR8+up0QGnX/I2/8/DC1ua5jwY1/k"
                + "atihFn/XJfhmAvWvm1GoPJJ0nfUs9RrW+TbjY+8eW0Mq9/7qF9Flcu8sMyzcUPsWXRMEAvTmEmKSMrzf78pEuwEMV7UOUZcqwf4ptf/BrWY/Axtq"
                + "jfPSvSpadY3+2SUmuby9tdhQmJI/JYbKMvOHeDFR1zqKnjF047z3CI7ubP6PP1oBw6ngvBzwZil7+Y/v4hOLKqIDDDvCY8RwKka2NDokt+2FtJQa"
                + "Mp/6O4fyZNx6f/jB/IrTYJcP6a4Zya85FMfJzgYSEP+e1Y5fhjVxCAlCb0jqZMmnMie1gUoor672GzvUh4moKT/+Ph9zzc+2rqQUDfhowgFJl/Qa"
                + "hC4qdiUqWsVC9YHi8fN0Oo24Bq3XgxJ1fbX1gQRgbiXvzEYvIpLPLIz77tAAFAAAAAEAAAAAAAAAhgBAkpwUVoAAA2AAAH7pLcE6AwAfAAAAAgAA"
                + "AAAAAACGAECSnBRVgAADYAAAf7T//3BqcykA/+Ogx7tdiRSAEQAAAAMAAAAAAAAAhgBAkpwUVoAAA2AAAHos2oAbAAAABAAAAAAAAACGAECSnBRU"
                + "IAADYAAAfbgj4SDUTjM/v9i7wAARAAAABQAAAAAAAACGAECSnBRWgAADYAAAeizagEwCAAAGAAAAAAAAAIJJg0IAAxACVhI4JBwYxgABIHyxepl3"
                + "qJ4CZBeu9TQGUCAAAH/DmXtotr/rTPWMXMj8v1pWQolyggsY5+eL0c2fZ6NcJ/vcijJe7qKJ2UL2ulJNjlz4/paRwIWF420lOvwNP0XIbPa+hhpN"
                + "+0LwTSN2MXbl6oIAaK13N6BmfHuvPTwGpXj9nvOiomOZXuuHRTCrp5eZejPEyDJfr+4bs5p6UETeJOG43ZmqH5Dw4+3cgSTaIhS4bVVsyc4Jp3OF"
                + "5CplVflFQt+n6K3r/Fc8FONsxe3lgSdkzvo1FKMwpUTAYq/lnxuZoVbB+MEtYuqMnZur4dK/zLonn8zjwK24OVFNrzcmiRIyhZysSYj7syYTR9Qx"
                + "pu1ey92cI+MqK3359rJS/4KzxERcG1VSTKjXVJtka0XDSFzoEnfUs9RrW+TbjY/6tcx3/QvmjtbTRmAEayLFveNZOUO8PGJBRZJwqcEHTKK3AApx"
                + "CemYhdjmJLwHj+y9G1ShV9TzzJjvM5kYE05SxBWaFpNaeHSUqxfFHlCHDzQkUkCh02wxuxMU069NuDDt05kIZ5t27eZ/uKvX0ZoJ5u/9dG+Doeg/"
                + "DYueHluhXhbYViVoH2wtpKDRlP/R3D+TJuPT/8YP5Fagj4L/prhnJrzzkcwMYpazX6yRSL01Q2pBaRT/JDzFeXqM5j2YA0/rvXew2d7ffIv4KlSt"
                + "wFVPxBUxXrxJ7c7g2nGYCBlzx2b9/sCtzUu/sDgC8Xy9pBWw5+w4iwk8PnAhKHAJdPviGLZjB5HeMiRoQBQAAAAHAAAAAAAAAIYAQJKcJFaAAANg"
                + "AAB+6S3BOgMAIQAAAAgAAAAAAAAAhgBAkpwsUcAAA2AAAH/b63KKPJREKKc3sOaM7VKWX56AGAAAAAkAAAAAAAAAhgBAkpwcVoAAA2AAAH7sT6hx"
                + "tJz7WRSAGAAAAAoAAAAAAAAAhgBAkpwcVYAAA2AAAH/dlfw61NF/MF1gEQAAAAsAAAAAAAAAhgBAkowcVoAAA2AAAHos2oA=",
            "68d6faed7988f1657c44ebc781790939",
            "a5e4d93efbb89525302014b5fe8d86cc",
            "66a4aeae69841c3b233e8034aa5e1892",
            "66a4aeae69841c3b233e8034aa5e1892",
            "dd82dd7085f345e5c4af8b6888edcc25",
            "dd82dd7085f345e5c4af8b6888edcc25",
            "8f2e6de1176783b899cd18d7b0d0823f",
            "9abd5a9c23d849d3cf7348151ff92779",
            "086604edb8bccbf23ca8d4e1493eaeed",
            "54c4c0f9717a0567988b31ab7cfa4007",
            "910716c99d377e0c39631c278233d03e",
            "910716c99d377e0c39631c278233d03e"
        );

    /// <summary>Three pictures with 10 bits and colours that are only half as wide.</summary>
    internal static VideoSample Vp9Deep { get; } =
        Create(
            "VP9",
            "REtJRgAAIABWUDkwMgAmAAoAAAABAAAAAwAAAAAAAAAyAgAAAAAAAAAAAACxJMGhAgAYgBKwkcEg4MewAAcAfLCDQH1VRotO+l4AAAB/w+TJV7TH"
                + "jPJK47G/vk2xJJYYLUS1qLdYUqdUp+M2CFtCzPh3WDsj6xrrDVCuegaPAtxVDEjMZL4r8S9LysW8KsZaIAs87N3mZoQWorXBU3jLi9yee1t9wYEj"
                + "1Qts08ICFeJpcCJalU4fH0ILyfzDttfaJM4B+ZfgEtQXLbr/XtEE/0p1KSz/rTHNjI+SF8R/t1Mc95sraoW0dIkUrVh1eyu7OhjPjDvfIjRE0NUx"
                + "n3lrHKDK9PKHGIZTd5iHbFyrTNb/DWxdpEUsTfc3X/1pzbdMi8+3LElFuNdrF1jgsacve2lHkMP/5124IfsUwUUf+Auu+ZSUKzTwExIcCSTgsidY"
                + "NLfwWTqCbUZpq427iHr5azfyRrEI/OyrIVeo3eaAglu97oM0rW0aXdBeNFbM9ttsxwrZ/wy9lNhFYk8kumNM9lCY4CFBDeqrYTnkxCFC+6e1LA9f"
                + "ztI4Sd2S7V5RPaCxuHtsGGU+aPgImCX5X29lPcozpr7Hb02Spg5uZl+sWOnehy1voMGuOsOQGN2VK3vdVoXi/sVDAWE0MsuPD/1NThk+DbzhtGDw"
                + "AxuaOLTufHNb/kUAbvLBRAvxj0UsNaCuS8VrPHHJT8Cs5BJDdYhmA/MQVAbbzombgDb0fccrRhZYBaqrBIvgnUTV1FPIRnoVIbHE7QkpcoPBYwhe"
                + "RCaC0pmy/nft9RxWllbdUKBwEgAAAAEAAAAAAAAAswAgSQ4CLIAAAYBgAAB6LNqAIwAAAAIAAAAAAAAAswAgSU4KLAAAAYBgAAB9uP/8FLvQhUkC"
                + "eUH+HYnGblqNmwA=",
            "2aa4df20e06c51c710466d233efac1d0",
            "a970b516cd26a162614b7fde5eac58f3",
            "882e5b51cfa34074c82b6759e9c19bee"
        );

    /// <summary>The packets of the only track.</summary>
    internal (MediaTrack Track, List<MediaPacket> Packets) Read()
    {
        using MediaReader reader = MediaReader.Open(ByteSource.FromMemory(File));
        var packets = new List<MediaPacket>();
        while (reader.TryRead(out MediaPacket packet))
            packets.Add(packet);
        return (reader.Tracks[0], packets);
    }

    /// <summary>The MD5 of the planes of a frame, one behind the other.</summary>
    internal static string SumOf(VideoFrame frame)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.MD5);
        for (int plane = 0; plane < frame.PlaneCount; plane++)
        {
            (int width, int height) = frame.GetPlaneSize(plane);
            int stride = width * frame.BytesPerSample;
            byte[] samples = new byte[stride * height];
            frame.CopyPlane(plane, samples, stride);
            hash.AppendData(samples);
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    private static VideoSample Create(string codec, string file, params string[] sums) =>
        new(codec, Convert.FromBase64String(file), sums);
}
