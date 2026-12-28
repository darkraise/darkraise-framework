using Darkraise.Audio;
using Darkraise.Audio.Aac;
using Darkraise.Audio.Encoders;
using Darkraise.Audio.Metadata;
using Darkraise.Audio.Vorbis;
using Darkraise.Audio.Wav;
using Darkraise.DependencyInjection;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Media;

namespace Darkraise.AotTests.Modules;

internal static class AudioChecks
{
    // fixtures/ogg/tone.ogg: half a second of a 440 Hz sine at amplitude 0.4, 22050 Hz mono, libvorbis.
    private const string ToneOgg =
        "T2dnUwACAAAAAAAAAAAsjnABAAAAADz27A4BHgF2b3JiaXMAAAAAASJWAAAAAAAAN7AAAAAAAACpAU9nZ1MAAAAAAAAAAAAALI5wAQEAAABef4"
        + "opDlr////////////////FA3ZvcmJpczQAAABYaXBoLk9yZyBsaWJWb3JiaXMgSSAyMDIwMDcwNCAoUmVkdWNpbmcgRW52aXJvbm1lbnQpAQAA"
        + "ABIAAABFTkNPREVSPWxpYnNuZGZpbGUBBXZvcmJpcyJCQ1YBAEAAABhCECoFrWOOOsgVIYwZoqBCyinHHULQIaMkQ4g6xjXHGGNHuWSKQsmB0J"
        + "BVAABAAACkHFdQckkt55xzoxhXzHHoIOecc+UgZ8xxCSXnnHOOOeeSco4x55xzoxhXDnIpLeecc4EUR4pxpxjnnHOkHEeKcagY55xzbTG3knLO"
        + "Oeecc+Ygh1JyrjXnnHOkGGcOcgsl55xzxiBnzHHrIOecc4w1t9RyzjnnnHPOOeecc84555xzjDHnnHPOOeecc24x5xZzrjnnnHPOOeccc84555"
        + "xzIDRkFQCQAACgoSiK4igOEBqyCgDIAAAQQHEUR5EUS7Ecy9EkDQgNWQUAAAEACAAAoEiGpEiKpViOZmmeJnqiKJqiKquyacqyLMuy67ouEBqy"
        + "CgBIAABQURTFcBQHCA1ZBQBkAAAIYCiKoziO5FiSpVmeB4SGrAIAgAAABAAAUAxHsRRN8STP8jzP8zzP8zzP8zzP8zzP8zzP8zwNCA1ZBQAgAA"
        + "AAgihkGANCQ1YBAEAAAAghGhlDnVISXAoWQhwRQx1CzkOppYPgKYUlY9JTrEEIIXzvPffee++B0JBVAAAQAABhFDiIgcckCCGEYhQnRHGmIAgh"
        + "hOUkWMp56CQI3YMQQrice8u59957IDRkFQAACADAIIQQQgghhBBCCCmklFJIKaaYYoopxxxzzDHHIIMMMuigk046yaSSTjrKJKOOUmsptRRTTL"
        + "HlFmOttdacc69BKWOMMcYYY4wxxhhjjDHGGCMIDVkFAIAAABAGGWSQQQghhBRSSCmmmHLMMcccA0JDVgEAgAAAAgAAABxFUiRHciRHkiTJkixJ"
        + "kzzLszzLszxN1ERNFVXVVW3X9m1f9m3f1WXf9mXb1WVdlmXdtW1d1l1d13Vd13Vd13Vd13Vd13Vd14HQkFUAgAQAgI7kOI7kOI7kSI6kSAoQGr"
        + "IKAJABABAAgKM4iuNIjuRYjiVZkiZplmd5lqd5mqiJHhAasgoAAAQAEAAAAAAAgKIoiqM4jiRZlqZpnqd6oiiaqqqKpqmqqmqapmmapmmapmma"
        + "pmmapmmapmmapmmapmmapmmapmmapmkCoSGrAAAJAAAdx3EcR3Ecx3EkR5IkIDRkFQAgAwAgAABDURxFcizHkjRLszzL00TP9FxRNnVTV20gNG"
        + "QVAAAIACAAAAAAAADHczzHczzJkzzLczzHkzxJ0zRN0zRN0zRN0zRN0zRN0zRN0zRN0zRN0zRN0zRN0zRN0zRN0zRN0zRNA0JDVgIAZAAAEJOQ"
        + "Sk6xV0YpxiS0XiqkFJPUe6iYYkw67alCBikHuYdKIaWg094ypZBSDHunmELIGOqhg5AxhbDX2nPPvfceCA1ZEQBEAQAAxiDGEGPIMSYlgxIxxy"
        + "RkUiLnnJROSialpFZazKSEmEqLkXNOSiclk1JaC6llkkprJaYCAAACHAAAAiyEQkNWBABRAACIMUgppBRSSjGnmENKKceUY0gp5ZxyTjnHmHQQ"
        + "KucYdA5KpJRyjjmnnHMSMgeVcw5CJp0AAIAABwCAAAuh0JAVAUCcAACAkHOKMQgRYxBCCSmFUFKqnJPSQUmpg5JSSanFklKMlXNSOgkpdRJSKi"
        + "nFWFKKLaRUY2kt19JSjS3GnFuMvYaUYi2p1Vpaq7nFWHOLNffIOUqdlNY6Ka2l1mpNrdXaSWktpNZiaS3G1mLNKcacMymthZZiK6nF2GLLNbWY"
        + "c2kt1xRjzynGnmusucecgzCt1ZxayznFmHvMseeYcw+Sc5Q6Ka11UlpLrdWaWqs1k9Jaaa3GkFqLLcacW4sxZ1JaLKnFWFqKMcWYc4st19Bari"
        + "nGnFOLOcdag5Kx9l5aqznFmHuKreeYczA2x547SrmW1nourfVecy5C1tyLaC3n1GoPKsaec87B2NyDEK3lnGrsPcXYe+45GNtz8K3W4FvNRcic"
        + "g9C5+KZ7MEbV2oPMtQiZcxA66CJ08Ml4lGoureVcWus91hp8zTkI0VruKcbeU4u9156bsL0HIVrLPcXYg4ox+JpzMDrnYlStwcecg5C1FqF7L0"
        + "rnIJSqtQeZa1Ay1yJ08MXooIsvAABgwAEAIMCEMlBoyIoAIE4AgEHIOaUYhEopCKGElEIoKVWMSciYg5IxJ6WUUloIJbWKMQiZY1Iyx6SEEloq"
        + "JbQSSmmplNJaKKW1llqMKbUWQymphVJaK6W0llqqMbVWY8SYlMw5KZljUkoprZVSWqsck5IxKKmDkEopKcVSUouVc1Iy6Kh0EEoqqcRUUmmtpN"
        + "JSKaXFklJsKcVUW4u1hlJaLKnEVlJqMbVUW4sx14gxKRlzUjLnpJRSUiultJY5J6WDjkrmoKSSUmulpBQz5qR0DkrKIKNSUootpRJTKKW1klJs"
        + "paTWWoy1ptRaLSW1VlJqsZQSW4sx1xZLTZ2U1koqMYZSWmsx5ppaizGUElspKcaSSmytxZpbbDmGUlosqcRWSmqx1ZZja7Hm1FKNKbWaW2y5xp"
        + "RTj7X2nFqrNbVUY2ux5lhbb7XWnDsprYVSWislxZhai7HFWHMoJbaSUmylpBhbbLm2FmMPobRYSmqxpBJjazHmGFuOqbVaW2y5ptRirbX2HFtu"
        + "PaUWa4ux5tJSjTXX3mNNORUAADDgAAAQYEIZKDRkJQAQBQAAGMMYYxAapZxzTkqDlHPOScmcgxBCSplzEEJIKXNOQkotZc5BSKm1UEpKrcUWSk"
        + "mptRYLAAAocAAACLBBU2JxgEJDVgIAUQAAiDFKMQahMUYp5yA0xijFGIRKKcack1ApxZhzUDLHnINQSuaccxBKCSGUUkpKIYRSSkmpAACAAgcA"
        + "gAAbNCUWByg0ZEUAEAUAABhjnDPOIQqdpc5SJKmj1lFrKKUaS4ydxlZ767nTGnttuTeUSo2p1o5ry7nV3mlNPbccCwAAO3AAADuwEAoNWQkA5A"
        + "EAEMYoxZhzzhmFGHPOOecMUow555xzijHnnIMQQsWYc85BCCFzzjkIoYSSOecchBBK6JyDUEoppXTOQQihlFI65yCEUkopnXMQSimllAIAgAoc"
        + "AAACbBTZnGAkqNCQlQBAHgAAYAxCzklprWHMOQgt1dgwxhyUlGKLnIOQUou5RsxBSCnGoDsoKbUYbPCdhJRaizkHk1KLNefeg0iptZqDzj3VVn"
        + "PPvfecYqw1595zLwAAd8EBAOzARpHNCUaCCg1ZCQDkAQAQCCnFmHPOGaUYc8w554xSjDHmnHOKMcacc85BxRhjzjkHIWPMOecghJAx5pxzEELo"
        + "nHMOQgghdM45ByGEEDrnoIMQQgidcxBCCCGEAgCAChwAAAJsFNmcYCSo0JCVAEA4AAAAIYQQQgghhBBCCCGEEEIIIYQQQgghhBBCCCGEEEIIIY"
        + "QQQgghhBBCCCGEEEIIIYQQQgghhBBCCCGEEEIIIYQQQgghhBBCCCGEEEIIIYQQQgghhBBCCCGEEEIIIYQQQgghhBBCCCGEEEIIIYQQQgghhBBC"
        + "CCGEEELonHPOOeecc84555xzzjnnnHPOOScAyLfCAcD/wcYZVpLOCkeDCw1ZCQCEAwAACkEopWIQSiklkk46KZ2TUEopkYNSSumklFJKCaWUUk"
        + "oIpZRSSggdlFJCKaWUUkoppZRSSimllFI6KaWUUkoppZTKOSmlk1JKKaVEzkkpIZRSSimlhFJKKaWUUkoppZRSSimllFJKKaWEEEIIIYQQQggh"
        + "hBBCCCGEEEIIIYQQQgghhBBCCCGEEEIIIYQCALgbHAAgEmycYSXprHA0uNCQlQBASAAAoBRzjkoIKZSQUqiYoo5CKSmkUkoKEWPOSeochVBSKK"
        + "mDyjkIpaSUQiohdc5BByWFkFIJIZWOOugolFBSKiWU0jkopYQUSkoplZBCSKl0lFIoJZWUQiohlVJKSCWVEEoKnaRUSgqppFRSCJ10kEInJaSS"
        + "Sgqpk5RSKiWllEpKJXRSQioppRBCSqmUEEpIKaVOUkmppBRCKCGFlFJKJaWSSkohlVRCCaWklFIooaRUUkoppZJSKQAA4MABACDACDrJqLIIG0"
        + "248AAUGrISACADAECUdNZpp0kiCDFFmScNKcYgtaQswxBTkonxFGOMOShGQw4x5JQYF0oIoYNiPCaVQ8pQUbm31DkFxRZjfO+xFwEAAAgCAASE"
        + "BAAYICiYAQAGBwgjBwIdAQQObQCAgQiZCQwKocFBJgA8QERIBQCJCYrShS4IIYJ0EWTxwIUTN5644YQObRAAAAAAABAA8AEAkFAAERHRzFVYXG"
        + "BkaGxwdHh8gIQEAAAAAAAIAHwAACQiQERENHMVFhcYGRobHB0eHyAhAQAAAAAAAAAAQEBAAAAAAAAgAAAAQEBPZ2dTAAQRKwAAAAAAACyOcAEC"
        + "AAAAP77MxhcWGxoaGRsbGhsaGhoaGxobGxkZGhoZO2yvkQ/dN3z7ywEAAABOXNOvGFhaWgLa+mo7FQAS7CoAAAAAAEBNOQIgC5e+zJInhgBe+5"
        + "p3SgRgQDfYVQAAAAAAgNUdAJhe1d8TAH77WnY8ADCgDXYVAAAAAACgtPgAAEqXl3ECnvtadjwAMGANdgngP99jAAAAAACq9u9gAJ77WnY8ADBg"
        + "A+wqAAAAAABA4wYBQGNX/xknAJ77WnZcAzBgA+wqAAAAAABAm5YBQM+W/owTAH77WnYyADCgA+wSwP+a2gEAAAAA0JeW6wAAnvtadkQDMAAKuw"
        + "oAAAAAAJBaIwEAJPEmGUMAPvsadzICMCAb7CoAAAAAAMDYHwAYGf1BBQBe+5p3TAMwoAPsKgAAAAAAQEw1AoAfnIwzAJ77WnYyADBgDXYVAAAA"
        + "AABg9QIApnf9mx4AnvtadjwAMKAD7CoAAAAAAEDbggFAmWopcQae+1p2XAMwYAPsKgAAAAAAQHddAIDGf/cQGwCe+1p2MgAwYAPsKgAAAAAAQH"
        + "edAoDGXLIYAp77WnZMAzDgYNhVAAAAAACAksVFACj31MUZAF77mndKBGBAR9hVAAAAAACA1SMAWNULF4gPAD77GndMAzAgG+wqAAAAAABAkAoA"
        + "UF96cQZ++1p2MgAwYA12FQAAAAAAYOwfAIzM/lQFfvtadjwAMKAD7CoAAAAAAEBawwAg+VFUPACe+1p2PAAwYAPsKgAAAAAAQL8tAEDPUvvjAD"
        + "77GneCAqALdhUAAAAAAKBNcwBQ5q7KGQCeuhpuVUAiAokOwPv/F4DtKABI4cqucy5c2FyIYna3+V1Ae7mDJ7TT/Hp6Jj65aR+9E09od5tvdYQD"
        + "AA==";

    internal static void Register(List<Check> checks)
    {
        checks.Add(new("Audio", "AudioDecoderRegistry finds each decoder and AddAudio resolves it", Registry));
        checks.Add(new("Audio/Wav", "WavDecoder decodes PCM and extensible float exactly and seeks", Wav));
        checks.Add(new("Audio/Vorbis", "VorbisDecoder decodes a tone and seeks to the exact frame", Vorbis));
        checks.Add(new("Audio/Flac", "FlacDecoder reads a frame of constant samples", Flac));
        checks.Add(new("Audio/Mpeg", "MpegDecoder counts and decodes frames without sound", Mpeg));
        checks.Add(
            new("Audio/Opus", "A packet of Opus is decoded by both of its parts", context => Opus(context, 15 << 3, 0.102599))
        );
        checks.Add(new("Audio/Opus/Silk", "A packet of Opus for voices is decoded", context => Opus(context, 9 << 3, 0.105015)));
        checks.Add(new("Audio/Opus/Celt", "A packet of Opus for music is decoded", context => Opus(context, 31 << 3, 2.668623)));
        checks.Add(new("Audio/Aac", "AAC is decoded once a host asks for it, and at twice the rate", Aac));
        checks.Add(new("Audio", "simd AudioResampler.Sum", SumAgrees));
        checks.Add(new("Audio/Encoders", "FLAC, Opus, AAC and Vorbis files hold the sound they were made of", Encoders));
        checks.Add(new("Audio/Metadata", "Bytes that are no audio file are refused", NoTags));
        checks.Add(new("Audio/Metadata/Id3", "Tags of an MP3 file are written and read", context => Tags(context, Mp3File())));
        checks.Add(new("Audio/Metadata/Mp4", "Tags of an MP4 file are written and read", context => Tags(context, Mp4File())));
        checks.Add(new("Audio/Metadata/Flac", "Tags of a FLAC file are written and read", context => Tags(context, FlacFile())));
        checks.Add(
            new(
                "Audio/Metadata/Ogg",
                "Tags of an Ogg file are written and read",
                context => Tags(context, Convert.FromBase64String(ToneOgg))
            )
        );
        checks.Add(new("Audio", "WaveformPeaks spreads a stream's minimum and maximum over its columns per lane", Peaks));
    }

    private static void Registry(CheckContext context)
    {
        AudioDecoderRegistry registry = AudioDecoderRegistry.CreateDefault();
        using (IByteSource wav = ByteSource.FromMemory(WavFile(1, 2, 16, PcmData())))
            context.Require(registry.Find(wav, null) is WavDecoder, "a RIFF WAVE header did not find the WAV decoder");
        using (IByteSource ogg = ByteSource.FromMemory(Convert.FromBase64String(ToneOgg)))
            context.Require(registry.Find(ogg, null) is VorbisDecoder, "an Ogg header did not find the Vorbis decoder");
        using (IByteSource empty = ByteSource.FromMemory(new byte[4]))
            context.Require(registry.Find(empty, ".ogg") is VorbisDecoder, "the .ogg extension did not find the Vorbis decoder");

        var container = new ServiceContainer();
        container.AddAudio();
        context.Require(
            container.GetRequiredService<AudioDecoderRegistry>().Decoders.Count == registry.Decoders.Count,
            "AddAudio did not register the default registry"
        );
    }

    private static void Wav(CheckContext context)
    {
        using (IByteSource source = ByteSource.FromMemory(WavFile(1, 2, 16, PcmData())))
        using (AudioStream stream = new WavDecoder().Open(source, AudioDecodeOptions.Default))
        {
            context.Require(
                stream.Info is { Codec: "PCM", SampleRate: 8000, Channels: 2, FrameCount: 3 },
                $"PCM info {stream.Info}"
            );
            var samples = new float[6];
            context.Require(stream.Read(samples) == 3, "the PCM file did not read 3 frames");
            float[] expected = [0, 0.5f, -1, 32767 / 32768f, -0.25f, 1 / 32768f];
            context.Require(samples.AsSpan().SequenceEqual(expected), $"PCM samples [{string.Join(", ", samples)}]");
            stream.Seek(1);
            context.Require(stream.Read(samples.AsSpan(0, 2)) == 1 && samples[0] == -1, "a seek to frame 1 did not read it");
        }

        float[] values = [0.125f, -0.75f, 1.5f];
        byte[] data = new byte[values.Length * 4];
        for (int i = 0; i < values.Length; i++)
            BitConverter.TryWriteBytes(data.AsSpan(i * 4), values[i]);
        using (IByteSource source = ByteSource.FromMemory(WavFile(3, 1, 32, data, extensible: true)))
        using (AudioStream stream = new WavDecoder().Open(source, AudioDecodeOptions.Default))
        {
            var samples = new float[3];
            context.Require(stream.Read(samples) == 3, "the float file did not read 3 frames");
            context.Require(samples.AsSpan().SequenceEqual(values), $"float samples [{string.Join(", ", samples)}]");
        }
    }

    // Sixteen samples of -5 in a file that does not tell how many there are.
    private static void Flac(CheckContext context)
    {
        byte[] file =
        [
            .. "fLaC"u8,
            0x80,
            0,
            0,
            34,
            0,
            16,
            0x10,
            0,
            .. new byte[6],
            0x01,
            0xF4,
            0x00,
            0xF0,
            .. new byte[20],
            .. (byte[])[0xFF, 0xF8, 0x64, 0x08, 0, 15, 0, 0, 0xFF, 0xFB, 0, 0],
        ];
        file[42 + 6] = (byte)Check(file.AsSpan(42, 6), 0x07, 8);
        int check = Check(file.AsSpan(42, 10), 0x8005, 16);
        (file[^2], file[^1]) = ((byte)(check >> 8), (byte)check);
        using IByteSource source = ByteSource.FromMemory(file);
        using AudioStream stream = AudioDecoderRegistry.CreateDefault().Open(source, null);
        context.Require(stream.Info is { Codec: "FLAC", SampleRate: 8000, Channels: 1, FrameCount: 16 }, $"{stream.Info}");
        float[] samples = new float[20];
        context.Require(stream.Read(samples) == 16 && samples[15] == -5 / 32768f, $"[{string.Join(", ", samples)}]");

        static int Check(ReadOnlySpan<byte> bytes, int polynomial, int size)
        {
            int check = 0;
            foreach (byte part in bytes)
            {
                check ^= part << (size - 8);
                for (int i = 0; i < 8; i++)
                    check = (check << 1 ^ ((check >> (size - 1) & 1) != 0 ? polynomial : 0)) & ((1 << size) - 1);
            }

            return check;
        }
    }

    private static void SumAgrees(CheckContext context)
    {
        Random random = context.Random(66);
        foreach (int length in (int[])[8, 16, 128, 1000])
        {
            float[] taps = [.. Enumerable.Range(0, length).Select(_ => random.NextSingle() - .5f)],
                samples = [.. Enumerable.Range(0, length + 3).Select(_ => random.NextSingle() - .5f)];
            float[] parts = new float[8];
            for (int i = 0; i < length; i++)
                parts[i % 8] += taps[i] * samples[i];
            for (int i = 0; i < 4; i++)
                parts[i] += parts[i + 4];
            float expected = parts[0] + parts[1] + (parts[2] + parts[3]),
                sum = AudioResampler.Sum(taps, samples);
            context.Require(expected == sum, $"{length} products are {sum} and not {expected}");
        }
    }

    private static void Encoders(CheckContext context)
    {
        const int Rate = 44_100;
        float[] samples = new float[2 * Rate / 2];
        for (int i = 0; i < samples.Length; i++)
            samples[i] = .4f * (float)Math.Sin(Math.Tau * (i % 2 == 0 ? 440 : 660) * (i / 2) / Rate);
        foreach (
            (AudioEncoderOptions options, MediaFormat format) in ((AudioEncoderOptions, MediaFormat)[])
                [
                    (new FlacEncoderOptions(), MediaFormat.Ogg),
                    (new OpusEncoderOptions(), MediaFormat.Ogg),
                    (new AacEncoderOptions(), MediaFormat.Mp4),
                    (new VorbisEncoderOptions(), MediaFormat.Ogg),
                ]
        )
        {
            using var file = new MemoryStream();
            using (var writer = AudioFileWriter.Create(file, format, options, Rate, 2))
            {
                writer.Write(samples);
                writer.Finish();
            }

            using IByteSource source = ByteSource.FromMemory(file.ToArray());
            using AudioStream stream = AudioDecoderRegistry.CreateDefault().WithAac().Open(source, null);
            float[] read = new float[samples.Length * 2];
            int frames = stream.Read(read);
            double level = 0;
            for (int i = frames / 2; i < frames; i++)
                level += read[i] * read[i];
            level = Math.Sqrt(level / (frames - frames / 2));
            context.Require(
                Math.Abs((double)frames / stream.Info.SampleRate - .5) < .001 && Math.Abs(level - .4 / Math.Sqrt(2)) < .01,
                $"{options.GetType().Name}: {frames} frames at {stream.Info.SampleRate} Hz with a level of {level}"
            );
        }
    }

    private static void Aac(CheckContext context)
    {
        // A channel whose lowest line is 1, at a gain of 188.
        byte[] packet = [0x01, 0x78, 0x00, 0x9C, 0x21, 0x00, 0xE0],
            file = [];
        for (int i = 0; i < 4; i++)
            file =
            [
                .. file,
                0xFF,
                0xF1,
                0x6C,
                0x40,
                (byte)(7 + packet.Length >> 3),
                (byte)(7 + packet.Length << 5 | 0x1F),
                0xFC,
                .. packet,
            ];
        using IByteSource source = ByteSource.FromMemory(file);
        context.Require(AudioDecoderRegistry.CreateDefault().Find(source, null) is null, "AAC is decoded unasked");
        using AudioStream stream = AudioDecoderRegistry.CreateDefault().WithAac().Open(source, null);
        context.Require(stream.Info is { Codec: "AAC", SampleRate: 8000, Channels: 1, FrameCount: 4096 }, $"{stream.Info}");
        float[] samples = new float[4096];
        int read = stream.Read(samples);
        double most = samples.Max();
        context.Require(read == 4096 && most is > 0.01 and < 1, $"{read} frames up to {most}");

        var track = new MediaTrack
        {
            Kind = MediaKind.Audio,
            Codec = MediaCodecs.Aac,
            CodecData = new byte[] { 0x15, 0x88 },
            TimeBase = MediaTimeBase.PerSecond(16000),
            SampleRate = 16000,
            Channels = 1,
        };
        AudioPacketDecoder decoder = AacAudio.CreatePacketDecoder(track);
        double twice = 0;
        for (int i = 0; i < 4; i++)
        {
            bool isDecoded = decoder.TryDecode(packet, out ReadOnlySpan<float> more);
            context.Require(isDecoded && more.Length == 2048, $"packet {i} has {more.Length} samples");
            foreach (float sample in more)
                twice = Math.Max(twice, sample);
        }

        context.Require(Math.Abs(twice - most) < 0.01 * most, $"at twice the rate the sound goes up to {twice} and not {most}");
    }

    private static void Mpeg(CheckContext context)
    {
        using IByteSource source = ByteSource.FromMemory(Mp3File());
        using AudioStream stream = AudioDecoderRegistry.CreateDefault().Open(source, null);
        context.Require(
            stream.Info is { Codec: "MP3", SampleRate: 44100, Channels: 2, FrameCount: 3 * 1152 },
            $"MP3 info {stream.Info}"
        );
        float[] samples = new float[8000];
        Array.Fill(samples, 1);
        int frames = 0;
        while (stream.Read(samples.AsSpan(2 * frames)) is > 0 and var read)
            frames += read;
        context.Require(frames == 3 * 1152 && !samples.AsSpan(0, 2 * frames).ContainsAnyExcept(0f), $"{frames} frames");
    }

    // Any bytes behind the first are a frame, and libopus says how loud that is.
    private static void Opus(CheckContext context, int kind, double loudness)
    {
        var track = new MediaTrack
        {
            Kind = MediaKind.Audio,
            Codec = MediaCodecs.Opus,
            TimeBase = MediaTimeBase.PerSecond(48000),
            SampleRate = 48000,
            Channels = 1,
        };
        AudioPacketDecoder decoder = AudioPacketDecoder.TryCreate(track)!;
        double sum = 0;
        for (int i = 0; i < 5; i++)
        {
            byte[] packet = new byte[120];
            for (int j = 1; j < packet.Length; j++)
                packet[j] = (byte)(j * 73 + i * 31 + (j * j >> 3));
            packet[0] = (byte)kind;
            context.Require(decoder.TryDecode(packet, out ReadOnlySpan<float> samples), "the packet was refused");
            context.Require(samples.Length == 960, $"{samples.Length} samples");
            foreach (float sample in samples)
                sum += sample * (double)sample;
        }

        double found = Math.Sqrt(sum / (5 * 960));
        context.Require(Math.Abs(found - loudness) < 1e-4, $"the sound has a loudness of {found} and not {loudness}");
    }

    private static void NoTags(CheckContext context)
    {
        try
        {
            AudioTagFile.Read(ByteSource.FromMemory(new byte[100]));
        }
        catch (UnsupportedFormatException)
        {
            return;
        }

        context.Require(false, "a hundred zeros were read as an audio file");
    }

    private static void Tags(CheckContext context, byte[] file)
    {
        var tags = new AudioTags
        {
            Title = "Native \u00FC",
            Genres = ["Jazz"],
            Chapters = [new(TimeSpan.FromSeconds(1), "One")],
            Other = new Dictionary<string, IReadOnlyList<string>> { ["MOOD"] = ["calm"] },
        };
        using var copy = new MemoryStream();
        AudioTagFile.Write(ByteSource.FromMemory(file), tags, copy);
        AudioTags read = AudioTagFile.Read(ByteSource.FromMemory(copy.ToArray())).Tags;
        context.Require(read.Title == tags.Title, $"the title is '{read.Title}'");
        context.Require(read.Genres is ["Jazz"], $"the genres are '{string.Join(',', read.Genres)}'");
        context.Require(read.Chapters.SequenceEqual(tags.Chapters), $"there are {read.Chapters.Count} chapters");
        context.Require(read.Other["mood"] is ["calm"], "the other text is missing");
    }

    // Three silent frames of 128 kbit/s.
    private static byte[] Mp3File()
    {
        var sound = new byte[3 * 417];
        for (int i = 0; i < sound.Length; i += 417)
            ((ReadOnlySpan<byte>)[0xFF, 0xFB, 0x90, 0]).CopyTo(sound.AsSpan(i));
        return sound;
    }

    // Only the header of the sound: 44,100 Hz.
    private static byte[] FlacFile() =>
        [.. "fLaC"u8, 0x80, 0, 0, 34, 16, 0, 16, 0, .. new byte[6], 0x0A, 0xC4, 0x42, 0xF0, 0, 0, 0xAC, 0x44, .. new byte[16]];

    // A movie header and no track.
    private static byte[] Mp4File() =>
        [0, 0, 0, 12, .. "ftypM4A "u8, 0, 0, 0, 116, .. "moov"u8, 0, 0, 0, 108, .. "mvhd"u8, .. new byte[100]];

    private static void Vorbis(CheckContext context)
    {
        using IByteSource source = ByteSource.FromMemory(Convert.FromBase64String(ToneOgg));
        using AudioStream stream = new VorbisDecoder().Open(source, AudioDecodeOptions.Default);
        context.Require(
            stream.Info is { Codec: "Vorbis", SampleRate: 22050, Channels: 1, FrameCount: 11025 },
            $"Vorbis info {stream.Info}"
        );

        var whole = new float[12000];
        int frames = 0,
            read;
        while ((read = stream.Read(whole.AsSpan(frames))) > 0)
            frames += read;
        context.Require(frames == 11025, $"the tone read {frames} frames, not 11025");

        double sumSquares = 0;
        for (int i = 4096; i < 8192; i++)
            sumSquares += whole[i] * (double)whole[i];
        double amplitude = Math.Sqrt(2 * sumSquares / 4096);
        context.Require(amplitude is > 0.38 and < 0.42, $"the tone's amplitude is {amplitude}, not about 0.4");

        foreach (int frame in new[] { 7000, 300 })
        {
            stream.Seek(frame);
            var again = new float[1000];
            context.Require(stream.Read(again) == again.Length, $"after a seek to {frame} the read came up short");
            context.Require(
                again.AsSpan().SequenceEqual(whole.AsSpan(frame, again.Length)),
                $"after a seek to {frame} the samples differ from the sequential decode"
            );
        }
    }

    private static void Peaks(CheckContext context)
    {
        using (IByteSource source = ByteSource.FromMemory(WavFile(1, 2, 16, PcmData())))
        using (AudioStream stream = new WavDecoder().Open(source, AudioDecodeOptions.Default))
        {
            WaveformPeaks peaks = WaveformPeaks.Compute(stream, 1);
            context.Require(
                peaks is { Lanes: 2, Columns: 1, FrameCount: 3 },
                $"{peaks.Lanes} lanes, {peaks.Columns} columns, {peaks.FrameCount} frames"
            );
            context.Require(
                peaks.Minimum(0)[0] == -1 && peaks.Maximum(0)[0] == 0,
                $"left {peaks.Minimum(0)[0]} to {peaks.Maximum(0)[0]}"
            );
            context.Require(
                peaks.Minimum(1)[0] == 1 / 32768f && peaks.Maximum(1)[0] == 32767 / 32768f,
                $"right {peaks.Minimum(1)[0]} to {peaks.Maximum(1)[0]}"
            );
        }

        using IByteSource ogg = ByteSource.FromMemory(Convert.FromBase64String(ToneOgg));
        using AudioStream tone = new VorbisDecoder().Open(ogg, AudioDecodeOptions.Default);
        WaveformPeaks wave = WaveformPeaks.Compute(tone, 64);
        context.Require(
            wave is { Lanes: 1, Columns: 64, FrameCount: 11025 },
            $"the tone gave {wave.Columns} columns of {wave.FrameCount} frames"
        );
        for (int column = 8; column < 56; column++)
        {
            float high = wave.Maximum(0)[column];
            float low = wave.Minimum(0)[column];
            context.Require(
                high is > 0.38f and < 0.45f && low is < -0.38f and > -0.45f,
                $"column {column} spans {low} to {high}"
            );
        }

        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        tone.Seek(0);
        try
        {
            WaveformPeaks.Compute(tone, 64, cancelled.Token);
            context.Require(false, "a cancelled computation returned");
        }
        catch (OperationCanceledException) { }
    }

    // Frames 0: (0, 0.5), 1: (-1, 32767/32768), 2: (-0.25, 1/32768), 16-bit little endian.
    private static byte[] PcmData()
    {
        short[] values = [0, 16384, -32768, 32767, -8192, 1];
        byte[] data = new byte[values.Length * 2];
        for (int i = 0; i < values.Length; i++)
            BitConverter.TryWriteBytes(data.AsSpan(i * 2), values[i]);
        return data;
    }

    private static byte[] WavFile(ushort tag, ushort channels, ushort bits, byte[] data, bool extensible = false)
    {
        using var file = new MemoryStream();
        using var writer = new BinaryWriter(file);
        int fmtSize = extensible ? 40 : 16;
        writer.Write("RIFF"u8);
        writer.Write(4 + 8 + fmtSize + 8 + data.Length);
        writer.Write("WAVE"u8);
        writer.Write("fmt "u8);
        writer.Write(fmtSize);
        writer.Write(extensible ? (ushort)0xFFFE : tag);
        writer.Write(channels);
        writer.Write(8000);
        writer.Write(8000 * channels * bits / 8);
        writer.Write((ushort)(channels * bits / 8));
        writer.Write(bits);
        if (extensible)
        {
            writer.Write((ushort)22);
            writer.Write(bits);
            writer.Write((1 << channels) - 1);
            writer.Write(tag);
            writer.Write([0x00, 0x00, 0x00, 0x00, 0x10, 0x00, 0x80, 0x00, 0x00, 0xAA, 0x00, 0x38, 0x9B, 0x71]);
        }

        writer.Write("data"u8);
        writer.Write(data.Length);
        writer.Write(data);
        writer.Flush();
        return file.ToArray();
    }
}
