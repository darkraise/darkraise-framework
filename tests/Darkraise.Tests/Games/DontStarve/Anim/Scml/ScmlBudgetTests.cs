namespace Darkraise.Tests.Games.DontStarve.Anim.Scml;

using System.Buffers.Binary;
using System.Diagnostics;
using System.Text;
using Darkraise.Games.DontStarve.Anim.Scml;
using Xunit;
using static Darkraise.Tests.Games.DontStarve.Anim.Scml.ScmlImportKit;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ScmlBudgetCollectionDefinition
{
    public const string Name = "ScmlBudget";
}

// Runs with nothing beside it: inside the parallel suite the import read 7159 ms against a limit measured on an idle
// machine, which measures the load rather than the code.
[Collection(ScmlBudgetCollectionDefinition.Name)]
public sealed class ScmlBudgetTests
{
    // The limit Step 3 sets: the slower of two measured runs of the import alone, times 1.25.
    private const int ImportBudgetMs = 1242;

    [Fact]
    [Trait("Category", "Corpus")]
    [Trait("Category", "Timing")]
    public void HertaImportStaysWithinItsBudget()
    {
        string? herta = ScmlCorpus.Projects().FirstOrDefault(p => Path.GetFileName(p) == "herta.scml");
        if (herta is null)
        {
            // The test script exits 0 on a skip, so a run that must measure fails instead.
            const string reason = "no-corpus: herta.scml is not in the SCML corpus";
            if (Environment.GetEnvironmentVariable("DARKRAISE_REQUIRE_CORPUS") == "1")
                Assert.Fail(reason);
            Assert.Skip(reason);
        }
        string temp = Directory.CreateTempSubdirectory("scmlbudget-").FullName;
        try
        {
            string copy = ScmlCorpus.CopyProject(herta, temp);
            string folder = Path.GetDirectoryName(copy)!;
            ScmlProject project;
            using (var stream = File.OpenRead(copy))
                project = ScmlReader.Read(stream, "herta.scml");
            byte[]? Read(string relative) =>
                ScmlImport.ImagePathRefusal("herta.scml", relative) is null && File.Exists(Path.Combine(folder, relative))
                    ? File.ReadAllBytes(Path.Combine(folder, relative))
                    : null;
            ScmlImport.Compile(project, "herta.scml", Read, null, new ScmlImportOptions(), CancellationToken.None);
            var times = new long[3];
            for (int i = 0; i < times.Length; i++)
            {
                var clock = Stopwatch.StartNew();
                ScmlImport.Compile(project, "herta.scml", Read, null, new ScmlImportOptions(), CancellationToken.None);
                times[i] = clock.ElapsedMilliseconds;
            }
            Array.Sort(times);
            Assert.True(
                times[1] <= ImportBudgetMs,
                $"herta.scml imported in {times[1]} ms, over the {ImportBudgetMs} ms budget."
            );
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }

    private static ScmlProject TwoImages() =>
        Project(
            [Folder(0, "a", SFile(0, "a/a-0.png", 64, 64), SFile(1, "a/a-1.png", 64, 64))],
            Entity(0, "ent", Clip(0, "idle", 100, true, [MKey(0, 0, Ref(0, 0, 0))], Line(0, "layer", TKey(0, 0, Obj(0, 0)))))
        );

    private static byte[] WithCorruptIdatCrc(byte[] png)
    {
        byte[] bytes = (byte[])png.Clone();
        int pos = 8;
        while (Encoding.ASCII.GetString(bytes, pos + 4, 4) != "IDAT")
            pos += 12 + BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(pos));
        bytes[pos + 8 + BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(pos)) + 3] ^= 0xFF;
        return bytes;
    }

    // Each 64 x 64 image decodes to 16,384 RGBA bytes; the second one's IDAT CRC is corrupt.
    private static string RefusalWithBudget(long maxDecodedImageBytes)
    {
        var images = new Dictionary<string, byte[]>
        {
            ["a/a-0.png"] = PngBytes(64, 64, 1),
            ["a/a-1.png"] = WithCorruptIdatCrc(PngBytes(64, 64, 2)),
        };
        return Refusal(() =>
            ScmlImport.Compile(
                TwoImages(),
                "herta.scml",
                path => images.GetValueOrDefault(path),
                null,
                new ScmlImportOptions(MaxDecodedImageBytes: maxDecodedImageBytes),
                CancellationToken.None
            )
        );
    }

    [Fact]
    public void The_budget_refuses_before_decoding_the_image_that_crosses_it() =>
        Assert.Equal(
            "Image 'a/a-1.png' in herta.scml could not be read: the project's images take more than 20,000 bytes decoded.",
            RefusalWithBudget(20_000)
        );

    [Fact]
    public void A_corrupt_image_under_the_budget_reports_its_own_failure()
    {
        string message = RefusalWithBudget(new ScmlImportOptions().MaxDecodedImageBytes);

        Assert.StartsWith("Image 'a/a-1.png' in herta.scml could not be read: ", message);
        Assert.Contains("fails its CRC check", message);
    }
}
