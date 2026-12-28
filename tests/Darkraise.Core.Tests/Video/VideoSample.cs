using System.Security.Cryptography;
using Darkraise.IO;
using Darkraise.Media;
using Darkraise.Video;
using Darkraise.Video.H264;

namespace Darkraise.Tests.Video;

/// <summary>Clips of 50 x 38 pixels that FFmpeg 7.1 writes with libvpx, libaom and libx264 from its test pictures, and the MD5 of the frames it decodes.</summary>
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

    /// <summary>Two groups of six pictures of AV1.</summary>
    internal static VideoSample Av1 { get; } =
        Create(
            "AV1",
            "GkXfo59ChoEBQveBAULygQRC84EIQoKEd2VibUKHgQJChYECGFOAZwEAAAAAAAdjEU2bdLpNu4tTq4QVSalmU6yBoU27i1OrhBZUrmtTrIHGTbuMU6uE"
                + "ElTDZ1OsggMFTbuMU6uEHFO7a1Osggc67AEAAAAAAABZAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"
                + "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAVSalmoCrXsYMPQkBNgIRMYXZmV0GETGF2ZkSJiECSwAAAAAAAFlSua0I5rgEAAAAAAAIw"
                + "14EBc8WIAAAAAAAAAAGcgQAitZyDdW5kiIEAhoVWX0FWMYOBASPjg4QF9eEA4JCwgTK6gSaagQJVsIRVuYEBY6KQgQAMAAoKAAAAAq4ym18wCOwBAAAA"
                + "AAAB1QAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"
                + "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"
                + "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"
                + "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"
                + "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"
                + "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAASVMNn1HNz0WPAi2PFiAAAAAAAAAABZ8icRaOHRU5DT0RFUkSHj0xhdmMgbGliYW9t"
                + "LWF2MWfIoUWjiERVUkFUSU9ORIeTMDA6MDA6MDEuMjAwMDAwMDAwAB9DtnVD1ueBAKNBH4EAAIAKCgAAAAKuMptfMAgyjAIUACzgBBBiCRKICN01AGnP"
                + "4gsxfUYnKtx5Tg9m3Xu+kJc/IyJaL4967MkqZXqnAME2EMBlc+pO5Ul3p+Xa2kPBxa8xwYUftVpbSBMtwvRqi0PZnyVHAuYafSuJpF05RhDjKZstRWOq"
                + "X/COXd2X57Gb4adSZPyVDKst72473+FUfFN8bDQrjQqK2nXQt7/AtebHQHSuUGtwJ+pWJCpSN2xobRnOKMhwNVpKB/AQabo1Kb3Ii4KvMK8oEBDWCJWE"
                + "3rNQBKMcBCuiVX+kkKeFbQMFCnq0ZpGM7426sNpRmQCdkIzwcLK6wRf+wPDSK8Xz2Mb2YQqM1f+EaF7q5dhEkCZLtVP7IyawFohjtAf4o5mBAGQAMhMz"
                + "AeBAAAAGz4AQQYgoAAAIAJkQo8OBAMgAMj0yAgCCAAAjXcAIIMQSFQAEALwC//+5z6cGAq97FBGVzaC1RF8RwoQFMXag9GvFsvxMQV3t2ehM2kHGw8cw"
                + "o5iBASwAMhIzAwEEQAAGzgAQQYgoAAAIAIWjrYEBkAAyJzIE4gaIAANjAAggxBQF0AQA3TmGTbjz32azfgfe/zS/1hu2ZRFQYKOZgQH0ADITMgUEBowA"
                + "A2gACCDEFAAABACOgKNBI4ECWIAKCgAAAAKuMptfMAgykAIUACzAAACRLoCA23F9fujiAnmGgqOWzHrlG8ral0iI4t/zHXtrNu1FtsOxTpn5nT0wORU6"
                + "ly3qw+GiL48CiFjr9PHGHAZ084QsBZahVRkQVmnLYMcS68EdI5D9O1gItzbJLhkF9XzwJbPpwlwBh43YsH5V2Sbj5wvwxSlaaKYjAV5ixcQQWZnVP2KT"
                + "MgsYz1mUAJolkAxNcBIM0v5JOiipeM+ijzG6Dm/8LW8tXrrN5ooGLGnFWb88Nq3nCTdZFUsQkJx6jHkRtcDsls6W2lfRCWevZ3aAGGHvAvvK/wtT1USB"
                + "Lj+UDSdo6Jbgl94T7tMi3K5aFgCIDmCmoYCihzbiBB9sKnMvzWPZ1ActyUb9WKOtgQK8ADInMgHgQAAAI11AAAEhSQBAAN0mBapDqmB+ETCXBj/rhj88"
                + "WrjlybcIo6aBAyAAMiAyAgCCAAAjXYAAASAcAEAA3Wx2Nsw0CfJAzft6jRB4g6OtgQOEADInMgMBBEAAA2FAEECKFBSABADeMa1k3/IPNi9EjHqyv3Zl"
                + "kqAqW0Ngo5mBA+gAMhMyBOIGiAADY0AQQIoUAAAEAJkQo6SBBEwAMh4yBQQGjAADaAAQQIoUBFAEANYCpMgiHk/0mgLxybIcU7trpLuPs4EAt4r3gQHx"
                + "ggNe8IEDu5GzggJYt4v3gQHxggNe8IIB6Q==",
            "0bd01ae18fe01a0f022c5d495d8244cf",
            "0bd01ae18fe01a0f022c5d495d8244cf",
            "769f084af37a2dfb217b6127d42f56f7",
            "769f084af37a2dfb217b6127d42f56f7",
            "6cc2ee03e7c13a00b2f38293883fb5d4",
            "6cc2ee03e7c13a00b2f38293883fb5d4",
            "fa7bf4f442e6efc70672dcc3f28d93d7",
            "41c773c94fd1ea9381ecc99a0dc27926",
            "bbd2ac7fe6ee02d25dfd724eb9fb59b6",
            "567cee3fa48f234458034096e0bbf935",
            "567cee3fa48f234458034096e0bbf935",
            "e79193e7d9cdfa5d4ac6f0f179b5fdcc"
        );

    /// <summary>The same in ten bits, with a colour for every sample.</summary>
    internal static VideoSample Av1Deep { get; } =
        Create(
            "AV1",
            "GkXfo59ChoEBQveBAULygQRC84EIQoKEd2VibUKHgQJChYECGFOAZwEAAAAAAAliEU2bdLpNu4tTq4QVSalmU6yBoU27i1OrhBZUrmtTrIHGTbuMU6uE"
                + "ElTDZ1OsggMFTbuMU6uEHFO7a1Osggk57AEAAAAAAABZAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"
                + "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAVSalmoCrXsYMPQkBNgIRMYXZmV0GETGF2ZkSJiECSwAAAAAAAFlSua0I5rgEAAAAAAAIw"
                + "14EBc8WIAAAAAAAAAAGcgQAitZyDdW5kiIEAhoVWX0FWMYOBASPjg4QF9eEA4JCwgTK6gSaagQJVsIRVuYEBY6KQgSBAAAoKIAAAAq4ym184QOwBAAAA"
                + "AAAB1QAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"
                + "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"
                + "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"
                + "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"
                + "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"
                + "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAASVMNn1HNz0WPAi2PFiAAAAAAAAAABZ8icRaOHRU5DT0RFUkSHj0xhdmMgbGliYW9t"
                + "LWF2MWfIoUWjiERVUkFUSU9ORIeTMDA6MDA6MDEuMjAwMDAwMDAwAB9DtnVF1eeBAKNB6IEAAIAKCiAAAAKuMptfOEAy1QMUACzgBBFhiQJAvoUBeBkq"
                + "FM6hCbIxU31W7kdbmSvfo1TsJylqiDW5HJaB0BkDnygU4BIthVoQMo4z26Tb+T7z9dGvqhIONTzsPE14RvccT6+WQrLwYkWJeJgayzX4niB8XGyIbm44"
                + "Pyv0uOkORBGMVcD0zxMEp2azU24QgIJH59oCj0Uou52fG30nZHOeNABwK1g8uGZIRkzhnhGqaf9Tu1ihORPjKenP+geTCAPZBGktkY0ct1KwQJsgfWEk"
                + "QTeAjP0OcnULHAeGjidxWtRowDVRxtefIzRrCFGj/KykXaMQ8srwt6QWUYG2taudaML7vqS8T1tgTD5Lvno8Lf+lo15+zyIlQzqOsb1L15pJ45p74jXO"
                + "NEgXX5W0eWf4LWF0n8fvCpGZkuXpNnJSK8Ra5wW/FHoV0IsDT1bD0CqXgKkudWzgWfBSoV/KrGIpcOU8PqlQQ3h+oWwy7xApstfjrgimS0OQsmRPaJqe"
                + "qSV6kE3eovsPWeQle9ueQLI9NWlAN9wgH/BY85TTJ3fgKtjaeVD01oEOhP/I70R58iJL4RGSMtF+c99YLx1yqxx93Hv0kQyBJzHrUpP62jfCo/AW2QCU"
                + "YQTDhGuuibqqsDh30F9Po5S0o5mBAGQAMhMzAeBAAAAGz4AQQAAoAAAIAJkQo9yBAMgAMlYyAgCCAAAjXgAYYwgSRJAEAN7gcuPb5UHtdUzpExdLYszV"
                + "9sv/QMpDJNQoXVYRbf5mAo9kV6Ky4B+4JjDDlfBj/Kysx0lkC+Gcj23Wgdt6fFaPVyx6yqOYgQEsADISMwMBBEAABs8AMMAAKAAACACJo7yBAZAAMjYy"
                + "BOIGiAADYwAYYwgUJJAEAN2aHFLd1FwkNEa64d6q2BCznnDDmLP9b1K1Q0/HRNdaF3pgd7WjrIEB9AAyJjIFBAaMAANoAAgiABR0UAQA36RlWd7iiHWh"
                + "Z3jlxxhXRC4mVShAo0HbgQJYgAoKIAAAAq4ym184QDLIAxQALSAIIcOJAkiuv5Y5BrVs5mu2VaBeKXOcnuweJ87zb9vjywbayy/p51snggvY+TxWkcal"
                + "mmfL25M186riJXCah5FcDRFQq/J0tp24dUVA6QQHwTJiXJUjaMWHOpvTFKqrTaCWva2mN7+C6N308vCRU8NeGgKVp+E5KjvbQr32QzPVXBHbXtLY3XnU"
                + "Ch1yaVydNZ3n3j04l+BMOmRojKTCorENC3Yp9HCu6TgkqO7yyIWFMLI7NQVA5/mG0WJtslbf6Qw/V54/nRpl+18xzf3MJNtd7vZm/XXpxm1Y2TkIVT9R"
                + "FW2mJf2xFwpFNFqd8iPt0u9JGVcmnEEjpc6ddrhgoTX1DwGG+Dc9xqiftEFrGbsnUJ61op5qJzSfaWNlQjN5YPUiv1PCs2YkESMkGqf9rHcs3eAqS51b"
                + "OBZ8FKhX8qsYilw5ZKS+WT9dRr4NpIPK6qXbHxVbyOenjAt9ZxNlKsWCZOcNWQwkdYNAwfZrhTMOgGPX2vtCsLd/LNsGe3tRG+ZAyoDKBPe+0p5HRRmI"
                + "hFzWrjYGGbn+g4TwoXEJX+gbyDX2aD2yijAvoHAJ6s4p3qSKBrOHv3hStCQwOx/rHIqAKpRvwKO1gQK8ADIvMgHgQAAAI16AAAEkUABAAN0mBaogalWO"
                + "tyBa66McFQjQWch/IxoB+Rwqy5OLzoijrIEDIAAyJjICAIIAACNfQAABIkgAQADbt6NgBcsGX/3yXAt69EhEDVQFeSUXo7OBA4QAMi0yAwEEQAADYYAQ"
                + "Q48URQAEAN1hFwCmluHjXya6qrJ4fLyGeL4kogBQo8Xun/6jwIED6AAyOjIE4gaIAANjACCAixR0EAQA3hFOFZljEk4/9YAFWiu6szQLg09a/fHvJlTQ"
                + "lfTH49q/CtEBa29S64CjrIEETAAyJjIFBAaMAANoACCAixQEEAQA1vC7ecE8CzMDakGaDDpMqLjmHumgHFO7a6S7j7OBALeK94EB8YIDXvCBA7uRs4IC"
                + "WLeL94EB8YIDXvCCAu0=",
            "e7f7d4d5da61295ee9a4f2d05bc9a935",
            "e7f7d4d5da61295ee9a4f2d05bc9a935",
            "5a5edcfc9ccf0e5cb19ac08ab5948be1",
            "5a5edcfc9ccf0e5cb19ac08ab5948be1",
            "ad6d81c6186fc02c077666e50eb5e13d",
            "5dfccbb54e57b6f1c3c4b9c62077fd3c",
            "b1dfa7418a29f393a2496ad185421ea5",
            "8f004e6940e88c7013eab146969fc029",
            "4e41796706940e6e087fcff88cd704ef",
            "82198cbe1c1d6ce4df13e51e1b93ce92",
            "e2e8532a1460f2bec877b10e271f24e3",
            "61a5ce94a8871bda48d19253649298ee"
        );

    /// <summary>Two groups of six pictures, shown in another order than they stand in.</summary>
    internal static VideoSample H264 { get; } =
        Create(
            "H.264",
            "AAAAIGZ0eXBpc29tAAACAGlzb21pc28yYXZjMW1wNDEAAAAIZnJlZQAAB7xtZGF0AAACqQYF//+l3EXpvebZSLeWLNgg2SPu73gyNjQgLSBjb3JlIDE2NC"
                + "ByMzEwOCAzMWUxOWY5IC0gSC4yNjQvTVBFRy00IEFWQyBjb2RlYyAtIENvcHlsZWZ0IDIwMDMtMjAyMyAtIGh0dHA6Ly93d3cudmlkZW9sYW4ub3JnL3gy"
                + "NjQuaHRtbCAtIG9wdGlvbnM6IGNhYmFjPTEgcmVmPTMgZGVibG9jaz0xOjA6MCBhbmFseXNlPTB4MzoweDExMyBtZT1oZXggc3VibWU9NyBwc3k9MSBwc3"
                + "lfcmQ9MS4wMDowLjAwIG1peGVkX3JlZj0xIG1lX3JhbmdlPTE2IGNocm9tYV9tZT0xIHRyZWxsaXM9MSA4eDhkY3Q9MSBjcW09MCBkZWFkem9uZT0yMSwx"
                + "MSBmYXN0X3Bza2lwPTEgY2hyb21hX3FwX29mZnNldD0tMiB0aHJlYWRzPTEgbG9va2FoZWFkX3RocmVhZHM9MSBzbGljZWRfdGhyZWFkcz0wIG5yPTAgZG"
                + "VjaW1hdGU9MSBpbnRlcmxhY2VkPTAgYmx1cmF5X2NvbXBhdD0wIGNvbnN0cmFpbmVkX2ludHJhPTAgYmZyYW1lcz0yIGJfcHlyYW1pZD0yIGJfYWRhcHQ9"
                + "MCBiX2JpYXM9MCBkaXJlY3Q9MSB3ZWlnaHRiPTEgb3Blbl9nb3A9MCB3ZWlnaHRwPTIga2V5aW50PTYga2V5aW50X21pbj0xIHNjZW5lY3V0PTAgaW50cm"
                + "FfcmVmcmVzaD0wIHJjX2xvb2thaGVhZD02IHJjPWNyZiBtYnRyZWU9MSBjcmY9MzAuMCBxY29tcD0wLjYwIHFwbWluPTAgcXBtYXg9NjkgcXBzdGVwPTQg"
                + "aXBfcmF0aW89MS40MCBhcT0xOjEuMDAAgAAAAfVliIQAn9dHZqAtGsyjO70zMfeOnBGL/X1Y3JIysUSMvc4hkvQbk4UKrUqWiUN3uLqJVO3FLPLt3Ohlg7"
                + "crpiWgaNvZvCMZ79UdqYQAa/XzK8gbf2okyeDNK6MqMvqBb32FpKLlYBy9AtxR4zWvlgVQVY2EFf5LDEjooRTtDAHr6kvUQdLJN7aFW6znItJBw0p+p+n6"
                + "O8D1fP0uzg0nkyBgt2EHGsmpOKt1BxgQ/QQEb52Z4/wZXBlgC7pQOXb2T66WWZiUlU44NR/dM+HRZKL5jJf6xUAjzR3Kvqtl4gJSa2x5yYm0dd/WcJgyZ9"
                + "WixtADY/SPItv23ZYnna2dqXksFPi5NejCD+40AlAZBV81Xh80NFiXJVFuuMWilogD90DCw4R4nsJs8X+auorSVZ1QVu2zbQMTxwF1+NIFuwTC4DwVw5em"
                + "rdt5zjiwnOcH/vPqOjxFNWOM7JqvgHA2yw5t/ucJO+ygXFkaAftijR2H/AF/iQz1b491Yzv9wW2DwboZb36U6lX4TFb4CWmJeZBTGUpMPiiRx1vz8uATkf"
                + "qWM8i3PIy/l08V493LCaHV8uMr32WVzMFbxcjVxOqqMqqIVyBPXd/B6mhOb1L1urwoQVM4UFaZE0DHHr249oCYJiwZYzfi/gm91idzBULPyAsA1ueHYYEA"
                + "AAAsQZojbER/1TiI/1uIBkgeCfsL/rqDHBsRznijtzo61L89diZs40E8XA37HzMAAAALQZ5BeIQ/+UXMCkEAAAALAZ5iakIf8aWYCkAAAAAVQZplSahBaJ"
                + "lMFPCH/JNi6W9AQHgLAAAACgGehGpCH6w5JkEAAAItZYiCAP/SrP3Go2WUjgBTCuftordqov+qqhdRV9ahhX/KiTTSNPfIX0BP7aWW7lrA+S5cn+5PA+Zl"
                + "qWXN/I8KxE4INbBkx/gxYKNEURfMTXG67HDXPk4rwDl0h7y2mvQ6NCuiK+1u1PeWQviUGocYnB5JRyKOXT8TdgPPZkv7ilyajnq3FryzlWLIp6a5eBihZA"
                + "Ky98BOH4+1NTku9dJ5JR1XyUHcac+TYOJx9dk49z0HIQUhDvvG24d2LqmVI5ZO55FlkHyiBCKdV4xujE49G1HEK5Bohg5t4evAcVUkgBW2JkC2CSIVq30s"
                + "a1eaw+m4Vn6JqCICoNvgs41ZivFq8VSCeC3pC1JkGb43F03qtT6AtP3fzgNomjGrwgbk5X1RxUTKQifL0jfzQe3jgp6DoTToZZyWxO69JYbJXVEXZ3FBT3"
                + "Xs6gu+efMpDfeRKAYzAg1LNxjCCXiLTyf5XiS+t2E8xvDlVvmxA+hQ/njeJhhm25n/dMgdPtlr5R3PXgYBIE/Y0/jXnMdSZWvZXtEjM5FoFspaWyp9AhiG"
                + "8ZxQEJpAGVHuDvf8y0hiu4YPO8KC05i2RHg/14kcEmZQktJ3TsHwVTR8htDtK8n18lZosB312PrMMV0bu0uZrMwJd6W5YjL1VDyVDMkP0uaZrs720VITZJ"
                + "IoCehZ7YpLyhRWj8wlvK0m6cZFZRtoJuP55dRDZE8TBel6o8R9GNTIFcHIFHHcGtajipsbPvpdNh0AAAAfQZojbEV/3AplBHQjtc8YVMbvJVASWkRGz8u0"
                + "DoflQQAAAAtBnkF4hD/KgVkLwwAAAAoBnmJqQh/xzFlAAAAAGEGaZUmoQWiZTBTwh4VGf5teZof4qXE9wQAAAAgBnoRqQh+NgAAAA5ptb292AAAAbG12aG"
                + "QAAAAAAAAAAAAAAAAAAAPoAAAEsAABAAABAAAAAAAAAAAAAAAAAQAAAAAAAAAAAAAAAAAAAAEAAAAAAAAAAAAAAAAAAEAAAAAAAAAAAAAAAAAAAAAAAAAA"
                + "AAAAAAAAAAAAAAACAAAC6XRyYWsAAABcdGtoZAAAAAMAAAAAAAAAAAAAAAEAAAAAAAAEsAAAAAAAAAAAAAAAAAAAAAAAAQAAAAAAAAAAAAAAAAAAAAEAAA"
                + "AAAAAAAAAAAAAAAEAAAAAAMgAAACYAAAAAACRlZHRzAAAAHGVsc3QAAAAAAAAAAQAABLAAAAgAAAEAAAAAAmFtZGlhAAAAIG1kaGQAAAAAAAAAAAAAAAAA"
                + "ACgAAAAwAFXEAAAAAAAtaGRscgAAAAAAAAAAdmlkZQAAAAAAAAAAAAAAAFZpZGVvSGFuZGxlcgAAAAIMbWluZgAAABR2bWhkAAAAAQAAAAAAAAAAAAAAJG"
                + "RpbmYAAAAcZHJlZgAAAAAAAAABAAAADHVybCAAAAABAAABzHN0YmwAAADAc3RzZAAAAAAAAAABAAAAsGF2YzEAAAAAAAAAAQAAAAAAAAAAAAAAAAAAAAAA"
                + "MgAmAEgAAABIAAAAAAAAAAEMTGF2YyBsaWJ4MjY0AAAAAAAAAAAAAAAAAAAAAAAAAAAY//8AAAA2YXZjQwFkAAr/4QAZZ2QACqzZRH4ibARAAAADAEAAAA"
                + "UDxIllgAEABmjr4RLIsP34+AAAAAAQcGFzcAAAAAEAAAABAAAAFGJ0cnQAAAAAAAAzWgAAAAAAAAAYc3R0cwAAAAAAAAABAAAADAAABAAAAAAYc3RzcwAA"
                + "AAAAAAACAAAAAQAAAAcAAABgY3R0cwAAAAAAAAAKAAAAAQAACAAAAAABAAAQAAAAAAIAAAQAAAAAAQAADAAAAAABAAAEAAAAAAEAAAgAAAAAAQAAEAAAAA"
                + "ACAAAEAAAAAAEAAAwAAAAAAQAABAAAAAAcc3RzYwAAAAAAAAABAAAAAQAAAAwAAAABAAAARHN0c3oAAAAAAAAAAAAAAAwAAASmAAAAMAAAAA8AAAAPAAAA"
                + "GQAAAA4AAAIxAAAAIwAAAA8AAAAOAAAAHAAAAAwAAAAUc3RjbwAAAAAAAAABAAAAMAAAAD11ZHRhAAAANW1ldGEAAAAAAAAAIWhkbHIAAAAAAAAAAG1kaX"
                + "JhcHBsAAAAAAAAAAAAAAAACGlsc3Q=",
            "ae6d4a925e220b4b66937ff19ff90c5d",
            "f10174a59f246dbb8dcba8ff7ad37d75",
            "87719cc65e39bd030ce6056e8604ebf8",
            "d96a5976b43f9e1552b9bab4432c179b",
            "e0d94a4cf4860a2eb1d000c00aca6f18",
            "744c284630d4701c6160a11bb4f51efb",
            "b982673378664c6386fd48012ce1602a",
            "63992660b89df0d7687af75769d30f5a",
            "4e67807dc4e2b409241368ac1a7eb8f1",
            "3e30c5915071465afd9be02c06e4a936",
            "60f0535689f1837c5c2dc8c29a0e6948",
            "f74d8aaced928fec76dfcac157411e8c"
        );

    /// <summary>Pictures whose rows are in part those of two fields, with 10 bits and colours in half the columns.</summary>
    internal static VideoSample H264Deep { get; } =
        Create(
            "H.264",
            "GkXfo6NChoEBQveBAULygQRC84EIQoKIbWF0cm9za2FCh4EEQoWBAhhTgGcBAAAAAAAL7hFNm3TAv4T8vLPFTbuLU6uEFUmpZlOsgaFNu4tTq4QWVK5rU6"
                + "yBzE27jFOrhBJUw2dTrIIBbk27jFOrhBxTu2tTrIILv+wBAAAAAAAAUwAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"
                + "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAFUmpZqa/hIxj3S0q17GDD0JATYCETGF2ZldBhExhdmZEiYhAksAAAAAAABZUrmtAnL+Ey1"
                + "cFFK4BAAAAAAAAjdeBAXPFiAAAAAAAAAABnIEAIrWcg3VuZIiBAIaPVl9NUEVHNC9JU08vQVZDg4EBI+ODhAX14QDgk7CBMrqBJpqBAZ2BDlWwhFW5gQFV"
                + "7oEA7AEAAAAAAAACAABjoq8BegAV/+EAGmd6ABW2zkETxEdgIgAAAwACAAADACg+KFSQAQAGaNuBEsiw/vr6ABJUw2fXv4THipmtc3POY8CLY8WIAAAAAA"
                + "AAAAFnyJlFo4dFTkNPREVSRIeMTGF2YyBsaWJ4MjY0Z8ihRaOIRFVSQVRJT05Eh5MwMDowMDowMS4yMDAwMDAwMDAAH0O2dUnvv4REe6JN54EAo0UWgQAA"
                + "gAAAAm4GBf//atxF6b3m2Ui3lizYINkj7u94MjY0IC0gY29yZSAxNjQgcjMxMDggMzFlMTlmOSAtIEguMjY0L01QRUctNCBBVkMgY29kZWMgLSBDb3B5bG"
                + "VmdCAyMDAzLTIwMjMgLSBodHRwOi8vd3d3LnZpZGVvbGFuLm9yZy94MjY0Lmh0bWwgLSBvcHRpb25zOiBjYWJhYz0wIHJlZj0zIGRlYmxvY2s9MTowOjAg"
                + "YW5hbHlzZT0weDM6MHgxMTMgbWU9aGV4IHN1Ym1lPTcgcHN5PTEgcHN5X3JkPTEuMDA6MC4wMCBtaXhlZF9yZWY9MSBtZV9yYW5nZT0xNiBjaHJvbWFfbW"
                + "U9MSB0cmVsbGlzPTEgOHg4ZGN0PTEgY3FtPTAgZGVhZHpvbmU9MjEsMTEgZmFzdF9wc2tpcD0xIGNocm9tYV9xcF9vZmZzZXQ9LTIgdGhyZWFkcz0xIGxv"
                + "b2thaGVhZF90aHJlYWRzPTEgc2xpY2VkX3RocmVhZHM9MCBucj0wIGRlY2ltYXRlPTEgaW50ZXJsYWNlZD10ZmYgYmx1cmF5X2NvbXBhdD0wIGNvbnN0cm"
                + "FpbmVkX2ludHJhPTAgYmZyYW1lcz0wIHdlaWdodHA9MCBrZXlpbnQ9NiBrZXlpbnRfbWluPTEgc2NlbmVjdXQ9MCBpbnRyYV9yZWZyZXNoPTAgcmNfbG9v"
                + "a2FoZWFkPTYgcmM9Y3JmIG1idHJlZT0xIGNyZj0zMC4wIHFjb21wPTAuNjAgcXBtaW49MCBxcG1heD04MSBxcHN0ZXA9NCBpcF9yYXRpbz0xLjQwIGFxPT"
                + "E6MS4wMACAAAAABQYBATKAAAACk2WIgiwnUQiKiDAhfgbQA+2IOygAQRORTh9u/xUIjLua1v4r+Aoi5KcPt3+wOrqOmSv+hbc0Ks/nXFIt+VKeiUe3J6ek"
                + "UlTB+Nvki07YLdt8ADgWBIwc0uAHCRFKBhawA6yYWzx4AszBJ5AKFkJyWgBkmkxYGRFqPm/Cw5YJTGx4ALTZn0zIw2SPApWWUQAHhslKFmb8UAHy0wAHwh"
                + "9gsn/44QAJDgAgVFzgWSHnAskPOBZIecCyR+OAyQuWAJC4oAkLigCSEVB/sNqcBZRlVdV52t+W/t4Ae5mnBetAl4AIImkU4Pt3+ikW/LKebbnR6R5UePvN"
                + "nnptoOpqqSpalXDyPG3zntSakHVR3GoVJf7YAOAlPEA7CgMAASIgEIEEB4PCBGUdPF57DzYI+lo8DlWuFgAPcD0tvAOCxe34A6sa0uekdB5laKmvNkQFfG"
                + "sHgfuuCVn81wfZNvF8P/hor/8/R84BBgAcDAOC4n4SHRvcUOmO4odMdxQ6Y7jtueVXckqu5JVdyUIq4ioO7EVhyALKMqr7jSZb2W/sBRE5FONl3+AWYyqu"
                + "g7ybW/W/t80hJdn+sVdR00V/0A6SsM7+byhzTtgt/75WrFl5dq8KummqegelD5X863StNtB1AB6EFmcNADkTCQIjiRBYPSIsHk1hBsmSU0mXAAcIygAU3a"
                + "xUAKW0jyRNvBVY1IXPCImER5GeXjphsdhI5ODaeKAPMnBAvSBItqCay//+Gjlq/eWr94DhZWYADrZmACXX9HPKysqNZrRERLhVdwPE1wqu4Hia4VXcDxNc"
                + "QjiO/9AtIGuU3evdpyZaDq8IQLLrb/26Xetv/fp9GIf4PCQGpBk/X7/ZrN/5MKKnk6Env2RMrkwVitPgo5mBAGQAAAAABQYBATKAAAAACEGaI3huPQhqo8"
                + "uBAMgAAAAABQYBATKAAAAAOkGaRXQb3hrLngBwXC6kl6wA8gtkIYAXJmIf89dpRAEWH+qhSaO96Vii/AmLC2et/EREuaQxjuOQQ1CjmoEBLAAAAAAFBgEB"
                + "MoAAAAAJQZpnYNx6whqAo7WBAZAAAAAABQYBATKAAAAAJEGaiWDe88AQffiVoHOVpBT3B1vV4Y/nikfPeuuTCxzVAtnSgKOsgQH0AAAAAAUGAQEygAAAAB"
                + "tBmqtg3vDm74EL3DfdGDG4Ov7kMqUZTTP+oQijQvOBAliAAAAABQYBATKAAAAC4mWIgQs9RCIqYMCFbwEK0gAdagwwAKXmaIo0Grf/gaBGZe8tTLNxf/QG"
                + "LM4imhq3f7ip0h7KiX/QW1o1gqa/3VLowkVRc1erNjyc31egFpSgYr/iihzTtgW/98AD1mxYAHADgBDHWkEInAiHNjwBaVai0LTg2SgAClh9jQLYasHiJ+"
                + "3xKAYk27gA6ojAkzx4ACxZBSmTEwAkkeAUhlyDA/hqwTYTQjXDgA+aaaAA+EPw1nvPP8cIASHAAEgFTK7nlV3Mqu5lV3MghCXOIOQhLmHIQlzDkIS5oRUH"
                + "+w2pwENobVqLLK40tbet/YMA9xvlhvWgK8ACl5jyNFx1N/+rViy8+1eFXTTKnoHpIdK/nW6VptoOoU5JJU9SU6DZim33p2tE0SDqsa41wLmv98AHAE48qC"
                + "eKAYAAwNgwgQQDweECGcKtBueWdE2CGqWjw8OlXCwACfcPpbeAcFjq34A6mNafPSOg8quRJrZsiAK+NYPAP3XBImfzXB5Mm3i+H/wVlLS/eAQYAA4DAOAl"
                + "CJ4kMEdL6iQIEZ7hIBxGe4SAcRnuMruaQKp3JKp3JKp3JQioCKiTMpA3IAhtDStQfctJlnvF//tVmaRRoPk7/AIbIbVqB7jSZZvFv7fS6MEjqPmr2KnSHN"
                + "0S/6htJVgcH/vqhpk7wUF/vqtWEi8XNXgzK0aMtXqPolDpb/bOkmmcg6gA8hAtzx4AcLEGgdXEiBYPSIsHk1hBsmSSaTVgACWDZKAAUytYqAFLaRZE0Vvg"
                + "qmNTHzwgiIMpJWenp8VNgeYKwnAbzxQAeInBAPqQJEzUCay+P/w0dhSDnsKQfwHAJhVUADrZmAAIAC/570ot+0gyDIMgyDIBrRpEEI1wqncDkI1wqncDkI"
                + "1wqncDkI1xCOI7j+g2RA+GuU3PXu00RkSDq+/622mWmddbvGnxpuMuM9VQxDz8HiVZLWS/9RLUS//DmEDda/Wv08nYk8np4zBbHgx+n6OngQK8AAAAAAUG"
                + "AQEygAAAABZBmiN4b3C/ur1gxuQzdwtSfPH/HIY1o6qBAyAAAAAABQYBAUKAAAAAGUGaRXQI95471MPGrjYMopSOZZ2woQ5BjUCjsYEDhAAAAAAFBgEBQo"
                + "AAAAAgQZpnYEe88H78v//54z/4a93AJ9yAJ91Enf4pf41YY1CjsoED6AAAAAAFBgEBQoAAAAAhQZqJYGe88JBV8Pqybraz7z0+cr5u5t//7zkT/0Fc/8dA"
                + "o7CBBEwAAAAABQYBAUKAAAAAH0Gaq2Ah08NSutQCfdNwmHTf4Lus/p54R/lKuf//jYAcU7trqr+ED9eUELuPs4EAt4r3gQHxggHK8IEJu5GzggJYt4v3gQ"
                + "HxggHK8IIGCw==",
            "eb2879d96287987fa88317c6be7b91c2",
            "b56e4acfe4718cb89b965e460457fae1",
            "2b3f77b76bc6b1461b78892151a9d37d",
            "49c44888fac212e16612f561e6119c25",
            "e6302e211e9672110e63d6ff452d15c2",
            "dbcabb43e923966a68aaa2d19671d9ab",
            "b0de25a2c8c92148e1c5a887c73b9671",
            "080eb9350a5db6d769019cae86fb7f1c",
            "b2c01797034ab4c91cc4e86f389451ec",
            "494a05cd0e059dd3250d791f80ebfa21",
            "ba32de8c14e2b408590456e8c107d381",
            "a356549b73849534c461f154745ae426"
        );

    /// <summary>What decodes every sample.</summary>
    internal static VideoDecodeOptions Options { get; } = VideoDecodeOptions.Default.WithH264();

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
