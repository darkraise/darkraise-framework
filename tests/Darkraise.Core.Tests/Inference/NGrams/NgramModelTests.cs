using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Darkraise.Imaging;
using Darkraise.Inference;
using Darkraise.Inference.NGrams;

namespace Darkraise.Tests.Inference.NGrams;

/// <summary>The numbers are those of KenLM's own programs, commit 38cf695980.</summary>
public sealed class NgramModelTests : IDisposable
{
    private const string KenLmHash = "57D3CBCAE03CAE90F5DF18317972FF4E070BB328A7CB929059159073BD5FFD2C";

    private readonly string _folder = Directory.CreateTempSubdirectory("darkraise-ngrams-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [InlineData("старый ship lands here", -1.31, 4, 0)]
    [InlineData("ship soon again", -2.45, 3, 0)]
    [InlineData("soon here lands старый", -7.35, 4, 0)]
    [InlineData("ship lands here", -3.3, 3, 0)]
    [InlineData("", -1.75, 0, 0)]
    [InlineData("nowhere старый ship soon", -6.85, 4, 1)]
    [InlineData("старый ship lands nowhere here", -5.1, 5, 1)]
    [InlineData(" \tстарый\u00A0ship\0lands\r\n\u2028here ", -1.31, 4, 0)]
    public void Sentences_score_as_in_KenLM(string sentence, double probability, int units, int unknown)
    {
        string text = Path.Combine(_folder, "model.arpa"),
            binary = Path.Combine(_folder, "model.bin");
        File.WriteAllText(text, ArpaFile.Write(ArpaFile.Reference));
        using NgramModel first = NgramModel.Load(text);
        first.Save(binary);
        using NgramModel second = NgramModel.Load(binary);

        foreach (NgramModel model in new[] { first, second })
        {
            NgramScore score = model.Score(sentence);
            Assert.Equal((4, NgramUnit.Word), (model.Order, model.Unit));
            Assert.Equal(probability, score.Log10Probability, 1e-5);
            Assert.Equal((units, unknown), (score.Units, score.UnknownUnits));
        }
    }

    [Fact]
    public void Units_have_their_places()
    {
        using NgramModel model = ArpaFile.Read(ArpaFile.Write(ArpaFile.Reference));

        (int, int, int)[] places =
        [
            .. model.ScoreUnits("старый  ship lands nowhere here").Select(u => (u.Start, u.Length, u.MatchedOrder)),
        ];
        float[] probabilities = [.. model.ScoreUnits("старый ship lands nowhere here").Select(u => u.Log10Probability)];

        Assert.Equal([(0, 6, 2), (8, 4, 3), (13, 5, 4), (19, 7, 1), (27, 4, 1)], places);
        Assert.All(probabilities.Zip([-0.4f, -0.2f, -0.05f, -2.85f, -1.3f]), pair =>
            Assert.Equal(pair.Second, pair.First, 1e-5f)
        );
        Assert.Empty(model.ScoreUnits(" "));
    }

    [Fact]
    public void A_saved_model_is_the_file_that_KenLM_writes()
    {
        string path = Path.Combine(_folder, "model.bin");
        using (NgramModel model = ArpaFile.Read(ArpaFile.Write(ArpaFile.Reference)))
            model.Save(path);

        byte[] file = File.ReadAllBytes(path);
        Assert.Equal(735, file.Length);
        Assert.Equal(KenLmHash, Convert.ToHexString(SHA256.HashData(file)));

        using (NgramModel loaded = NgramModel.Load(path))
            loaded.Save(path + "2");
        Assert.Equal(file, File.ReadAllBytes(path + "2"));
    }

    [Fact]
    public void A_table_grows_for_the_ends_that_a_text_does_not_list()
    {
        using NgramModel model = ArpaFile.Read(ArpaFile.Write(ArpaFile.Crowded));
        string path = Path.Combine(_folder, "model.bin");
        model.Save(path);
        using NgramModel saved = NgramModel.Load(path);

        foreach (
            (string sentence, double probability) in new[]
            {
                ("старый ship lands here", -1.06),
                ("ship soon again", -4),
                ("soon here lands старый", -7.35),
                ("nowhere старый ship soon", -6.85),
            }
        )
        {
            Assert.Equal(probability, model.Score(sentence).Log10Probability, 1e-5);
            Assert.Equal(model.Score(sentence), saved.Score(sentence));
        }
    }

    [Fact]
    public void Special_words_in_a_text_are_unknown()
    {
        using NgramModel model = ArpaFile.Read(ArpaFile.Write(ArpaFile.Reference));

        NgramScore unknown = model.Score("ship nowhere soon");

        foreach (string word in new[] { "<s>", "</s>", "<unk>", "\uD800" })
            Assert.Equal(unknown, model.Score($"ship {word} soon"));
        Assert.Equal(3, unknown.Units);
        Assert.Equal(1, unknown.UnknownUnits);
    }

    [Fact]
    public void A_model_whose_words_are_characters_counts_characters()
    {
        using NgramModel model = ArpaFile.Read(
            ArpaFile.Write(
                ["-99|<s>|-0.5", "-1|</s>", "-0.5|a|-0.1", "-0.6|\u2581", "-0.7|\U0001F600|0"],
                ["-0.2|a \u2581", "-0.3|\u2581 \U0001F600"]
            )
        );

        Assert.Equal(NgramUnit.Character, model.Unit);
        IReadOnlyList<NgramUnitScore> units = model.ScoreUnits("a \U0001F600\u00A0\uD800");
        Assert.Equal(
            [(0, 1, 1), (1, 1, 2), (2, 2, 2), (4, 1, 1), (5, 1, 1)],
            units.Select(u => (u.Start, u.Length, u.MatchedOrder))
        );
        // No unknown word is in the file; it gets -100, as in KenLM.
        Assert.Equal(-100, units[4].Log10Probability);
        Assert.Equal(1, model.Score("a \U0001F600\u00A0\uD800").UnknownUnits);
    }

    [Theory]
    [InlineData("\\data\\", "data", "neither")]
    [InlineData("ngram 2=7", "ngram 3=7", "line 3: it does not say how many 2-grams")]
    [InlineData("ngram 2=7", "ngram 2=-7", "line 3: it does not say how many 2-grams")]
    [InlineData("ngram 2=7", "ngram 2=700", "line 5: 700 2-grams are declared")]
    [InlineData("ngram 2=7", "ngram 2=8", "line 27: a number is missing or wrong")]
    [InlineData("ngram 2=7", "ngram 2=6", "line 25: the line \\3-grams: is not here")]
    [InlineData("\\2-grams:", "\\3-grams:", "line 18: the line \\2-grams: is not here")]
    [InlineData("-1.7\tagain", "-1.7\tship", "line 16: the word is there twice")]
    [InlineData("-1.7\tagain", "-1.7\t<unk>", "line 16: the word <unk> is there twice")]
    [InlineData("-1.7\tagain", "-1.7", "line 16: the word is missing")]
    [InlineData("-1.7\tagain", "-1.7\ta\0gain", "line 16: the word is missing or has a zero byte")]
    [InlineData("-1.7\tagain", "-1.7\tagain\t0\t0", "line 16: the line has more")]
    [InlineData("<s>\t", "<S>\t", "the words <s> and </s> are not among")]
    [InlineData("-0.6\tlands here", "-0.6\tlands there", "line 21: it has fewer than 2 words, or one")]
    [InlineData("-0.6\tlands here", "-0.6\tlands", "line 21: it has fewer than 2 words, or one")]
    [InlineData("-0.6\tlands here", "-0.6\tship soon", "line 23: the sequence is there twice")]
    [InlineData("-0.6\tlands here", "0.6\tlands here", "line 21: the logarithm of a probability is over 0")]
    [InlineData("-0.6\tlands here", "-inf\tlands here", "line 21: a number is missing or wrong")]
    [InlineData("-0.6\tlands here", "-1e99\tlands here", "line 21: a number is missing or wrong")]
    [InlineData("-0.6\tlands here", "nan\tlands here", "line 21: a number is missing or wrong")]
    [InlineData("-0.7\tship soon", "-0.7\tship lands", "the words before the last one are no sequence")]
    [InlineData("старый ship lands here", "старый ship lands here\t-1", "a sequence of the greatest length has a backoff")]
    [InlineData("\\end\\", "\\5-grams:", "the line \\end\\ is not here")]
    public void A_damaged_text_is_refused(string part, string replacement, string message)
    {
        string text = ArpaFile.Write(ArpaFile.Reference);
        int place = text.IndexOf(part, StringComparison.Ordinal);
        text = string.Concat(text.AsSpan(0, place), replacement, text.AsSpan(place + part.Length));

        FileFormatException error = Assert.ThrowsAny<FileFormatException>(() => ArpaFile.Read(text));

        Assert.IsNotType<InferenceLimitExceededException>(error);
        Assert.Contains(message, error.Message);
    }

    [Fact]
    public void Orders_that_no_table_has_are_refused()
    {
        string[] one = ["-99|<s>|-0.5", "-1|</s>"];
        Assert.Contains("order 1,", Assert.Throws<UnsupportedFormatException>(() => ArpaFile.Read(ArpaFile.Write(one))).Message);
        string[][] many = [one, .. Enumerable.Repeat<string[]>([], 16)];
        Assert.Contains(
            "more than 16",
            Assert.Throws<UnsupportedFormatException>(() => ArpaFile.Read(ArpaFile.Write(many))).Message
        );
        using NgramModel most = ArpaFile.Read(ArpaFile.Write(many[..16]));
        Assert.Equal(-1.5, most.Score("").Log10Probability, 1e-5);
    }

    [Fact]
    public void A_damaged_binary_is_refused()
    {
        byte[] good = Binary();
        // The header, the counts and the table of 13 words.
        foreach (
            (int offset, byte[] bytes, string message) in new (int, byte[], string)[]
            {
                (49, "4"u8.ToArray(), "another version than 5"),
                (60, [1], "other number formats"),
                (88, [1], "the order 1,"),
                (88, [17], "the order 17,"),
                (92, BitConverter.GetBytes(0.5f), "no number from 1"),
                (92, BitConverter.GetBytes(float.NaN), "no number from 1"),
                (92, BitConverter.GetBytes(1e30f), "need more room than"),
                (92, BitConverter.GetBytes(100f), "need more room than"),
                (96, [1], "probing tables with rest costs"),
                (96, [2], "holds a trie,"),
                (96, [5], "a quantized trie with compressed pointers"),
                (96, [9], "the unknown type 9"),
                (100, [0], "without its list of words"),
                (104, [1], "tables of version 1"),
                (108, BitConverter.GetBytes(ulong.MaxValue), "declares 18446744073709551615 sequences"),
                (108, [7], "it has 9 words, and 7 sequences"),
                (144, [1], "a vocabulary of version 1"),
                (148, [7], "it has 7 words"),
                (148, [0], "it has 0 words"),
                (good.Length - 1, "x"u8.ToArray(), "its list of words"),
                (good.Length - 6, [0], "its list of words"),
                (good.Length - 55, "x"u8.ToArray(), "its list of words"),
            }
        )
        {
            byte[] file = [.. good];
            bytes.CopyTo(file, offset);
            FileFormatException error = Assert.ThrowsAny<FileFormatException>(() => ArpaFile.Read(file));
            Assert.Contains(message, error.Message);
        }

        byte[] numbers = [.. good];
        int entry = Enumerable
            .Range(0, 13)
            .Select(i => 152 + (i * 12))
            .First(i => BinaryPrimitives.ReadUInt64LittleEndian(good.AsSpan(i)) != 0);
        numbers[entry + 8] = 200;
        Assert.Contains("the number 200", Assert.Throws<MalformedFileException>(() => ArpaFile.Read(numbers)).Message);

        foreach ((int start, int count, int size) in new[] { (152, 13, 12), (152 + (13 * 12) + (10 * 8), 10, 16) })
        {
            byte[] full = [.. good];
            for (int i = 0; i < count; i++)
                full[start + (i * size)] |= 1;
            Assert.Contains("has no empty entry", Assert.Throws<MalformedFileException>(() => ArpaFile.Read(full)).Message);
        }
    }

    [Fact]
    public void A_cut_or_changed_file_gives_a_format_error_or_a_model()
    {
        foreach (byte[] good in new[] { Binary(), Encoding.UTF8.GetBytes(ArpaFile.Write(ArpaFile.Reference)) })
        {
            for (int length = 0; length < good.Length - 1; length++)
                Assert.ThrowsAny<FileFormatException>(() => ArpaFile.Read(good[..length]));

            Random random = new(7);
            for (int i = 0; i < 4000; i++)
            {
                byte[] file = [.. good];
                for (int changes = random.Next(1, 4); changes > 0; changes--)
                    file[random.Next(file.Length)] = (byte)random.Next(256);
                try
                {
                    using NgramModel model = ArpaFile.Read(file);
                    Assert.Equal(5, model.ScoreUnits("старый ship lands here soon").Count);
                }
                catch (FileFormatException) { }
            }
        }
    }

    [Fact]
    public void A_file_over_a_limit_is_refused()
    {
        byte[] text = Encoding.UTF8.GetBytes(ArpaFile.Write(ArpaFile.Reference));
        foreach (byte[] file in new[] { Binary(), text })
        {
            foreach (
                (InferenceLimits limits, string message) in new[]
                {
                    (new InferenceLimits { MaxFileBytes = 300 }, "300 are allowed"),
                    (new InferenceLimits { MaxVocabulary = 8 }, "9 words, and 8 are allowed"),
                    (new InferenceLimits { MaxNgrams = 21 }, "22 n-grams, and 21 are allowed"),
                    (new InferenceLimits { MaxHeaderBytes = 40 }, "40"),
                }
            )
                Assert.Contains(
                    message,
                    Assert.Throws<InferenceLimitExceededException>(() => ArpaFile.Read(file, limits)).Message
                );
            using NgramModel model = ArpaFile.Read(
                file,
                new InferenceLimits
                {
                    MaxVocabulary = 9,
                    MaxNgrams = 22,
                    MaxHeaderBytes = 55,
                }
            );
            Assert.Equal(-1.75, model.Score("").Log10Probability, 1e-5);
        }

        Assert.Contains(
            "longer than the 20 bytes",
            Assert
                .Throws<InferenceLimitExceededException>(() => ArpaFile.Read(text, new InferenceLimits { MaxStringBytes = 20 }))
                .Message
        );
    }

    [Fact]
    public void Ends_that_a_text_does_not_list_count_once_for_the_limit()
    {
        string crowded = ArpaFile.Write(ArpaFile.Crowded);

        using NgramModel model = ArpaFile.Read(crowded, new InferenceLimits { MaxNgrams = 25 });

        Assert.Equal(-1.06, model.Score("старый ship lands here").Log10Probability, 1e-5);
        Assert.Throws<InferenceLimitExceededException>(() => ArpaFile.Read(crowded, new InferenceLimits { MaxNgrams = 19 }));
    }

    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void A_binary_with_a_probability_that_is_no_number_gives_no_score(float value)
    {
        byte[] file = Binary();
        for (int word = 0; word < 10; word++)
            BitConverter.GetBytes(value).CopyTo(file, 152 + (13 * 12) + (word * 8));
        using NgramModel model = ArpaFile.Read(file);

        Assert.Contains("is damaged", Assert.Throws<MalformedFileException>(() => model.ScoreUnits("ship")).Message);
        Assert.Throws<MalformedFileException>(() => model.Score(""));
    }

    [Fact]
    public void A_search_can_be_cancelled_between_the_words()
    {
        using NgramModel model = ArpaFile.Read(Binary());

        Assert.ThrowsAny<OperationCanceledException>(() => model.Score("ship", new CancellationToken(canceled: true)));
        Assert.ThrowsAny<OperationCanceledException>(() => model.ScoreUnits("ship", new CancellationToken(canceled: true)));
    }

    [Fact]
    public async Task A_disposed_model_ends_after_the_last_call()
    {
        for (int round = 0; round < 50; round++)
        {
            NgramModel model = ArpaFile.Read(Binary());
            using ManualResetEventSlim started = new();
            Task[] readers =
            [
                .. Enumerable
                    .Range(0, 4)
                    .Select(_ =>
                        Task.Run(() =>
                        {
                            while (true)
                            {
                                NgramScore score = model.Score("старый ship lands here");
                                started.Set();
                                Assert.Equal(-1.31, score.Log10Probability, 1e-5);
                            }
                        })
                    ),
            ];
            started.Wait(TestContext.Current.CancellationToken);
            model.Dispose();
            model.Dispose();
            foreach (Task reader in readers)
                await Assert.ThrowsAsync<ObjectDisposedException>(() => reader);
            Assert.Throws<ObjectDisposedException>(() => model.Save(Path.Combine(_folder, "model.bin")));
        }

        Assert.Empty(Directory.EnumerateFiles(_folder));
    }

    [Fact]
    [Trait("Category", "ModelFiles")]
    public void KenLMs_own_model_scores_as_in_KenLM()
    {
        string? folder = Environment.GetEnvironmentVariable("DARKRAISE_INFERENCE_MODELS");
        Assert.SkipWhen(string.IsNullOrEmpty(folder), "DARKRAISE_INFERENCE_MODELS names no folder of models");
        string binary = Path.Combine(_folder, "test.bin");
        using NgramModel text = NgramModel.Load(Path.Combine(folder!, "kenlm", "test.arpa"));
        text.Save(binary);
        using NgramModel tables = NgramModel.Load(binary);

        foreach (NgramModel model in new[] { text, tables })
        {
            Assert.Equal(5, model.Order);
            Assert.Equal(-1.56798, model.Score("looking on a little more loin").Log10Probability, 1e-5);
            Assert.Equal(-17.59207, model.Score("also would consider beyond .").Log10Probability, 1e-5);
        }
    }

    private byte[] Binary()
    {
        string path = Path.Combine(_folder, Guid.NewGuid().ToString("N"));
        using (NgramModel model = ArpaFile.Read(ArpaFile.Write(ArpaFile.Reference)))
            model.Save(path);
        byte[] file = File.ReadAllBytes(path);
        File.Delete(path);
        return file;
    }
}
