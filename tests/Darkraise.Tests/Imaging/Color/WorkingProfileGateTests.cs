using System.IO.Compression;
using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Gpu;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Xunit;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;

namespace Darkraise.Imaging.Tests.Color;

// A document's working profile is a matrix RGB profile. The reader parses lookup-table, gray and CMYK profiles too,
// so every place that takes a working profile has to refuse them itself.
// In the VerificationHooks collection because the second test saves: an unserialized save can take an armed fault
// injection meant for another test.
[Collection("VerificationHooks")]
public sealed class WorkingProfileGateTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() =>
        global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });

    private static Task<Document> NewDocument(EngineRuntime engine) =>
        engine.Documents.CreateAsync(new SizeI(32, 32), 72, ColorDepth.Bpc8, ColorProfileId.SRgb, BackgroundFill.White, Ct);

    [Fact]
    public async Task A_table_based_rgb_profile_is_not_a_working_profile()
    {
        byte[] icc = IccProfileBuilder.RgbTable(2).Build();
        ColorProfile table = ColorProfile.Parse(icc);
        Assert.Equal(ColorSpaceClass.Rgb, table.ColorSpace);
        Assert.False(table.IsMatrixShaper);
        Assert.Throws<InvalidOperationException>(() => table.RgbToXyz);
        Assert.Throws<InvalidOperationException>(() => table.Trc);

        await using var engine = NewEngine();
        Assert.Throws<UnsupportedFormatException>(() => engine.Color.RegisterProfile(icc));
        Assert.Throws<UnsupportedFormatException>(() => engine.Color.EnsureRegistered(table));
        Assert.Throws<UnsupportedFormatException>(() => engine.Color.EnsureRegistered(ColorProfile.LabD50));

        // The refusal a CMYK profile gets is the one to match.
        var document = await NewDocument(engine);
        ColorProfile cmyk = ColorProfile.Parse(IccProfileBuilder.CmykTable(withB2A: true).Build());
        var refused = await document.ExecuteAsync(new AssignProfileCommand(cmyk), null, Ct);
        Assert.False(refused.Succeeded);

        foreach (
            DocumentCommand command in new DocumentCommand[]
            {
                new AssignProfileCommand(table),
                new ConvertToProfileCommand(table),
            }
        )
        {
            var result = await document.ExecuteAsync(command, null, Ct);

            Assert.False(result.Succeeded);
            Assert.Equal(refused.Failure!.Code, result.Failure!.Code);
            Assert.Contains("matrix", result.Failure.Message, StringComparison.Ordinal);
            Assert.Equal(ColorProfile.SRgb.Id, document.CurrentRevision.Profile);
        }
        Assert.False(engine.Color.TryGetProfile(table.Id, out _));

        byte[] png = PngBuilder.FromBgra8WithIcc(SyntheticImage.Bgra8(8, 8, seed: 5), new SizeI(8, 8), icc);
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.png");
        await File.WriteAllBytesAsync(path, png, Ct);
        try
        {
            var opened = await engine.Documents.OpenAsync(path, ct: Ct);

            Assert.Equal(ColorProfileId.SRgb, opened.Document.CurrentRevision.Profile);
            Assert.False(engine.Color.TryGetProfile(table.Id, out _));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task A_refusal_names_the_profile_without_its_control_characters()
    {
        byte[] icc = IccProfileBuilder
            .Gray(2.2)
            .WithTag("desc", IccProfileBuilder.MultiLocalizedTag("forged\n[ERROR] \u001b[31mred"))
            .Build();
        Assert.Contains('\n', ColorProfile.Parse(icc).Description);

        await using var engine = NewEngine();
        var refused = Assert.Throws<UnsupportedFormatException>(() => engine.Color.RegisterProfile(icc));
        Assert.DoesNotContain(refused.Message, char.IsControl);
        Assert.Contains("'forged?[ERROR] ?[31mred'", refused.Message);

        var document = await NewDocument(engine);
        var assign = await document.ExecuteAsync(new AssignProfileCommand(ColorProfile.Parse(icc)), null, Ct);
        Assert.False(assign.Succeeded);
        Assert.DoesNotContain(assign.Failure!.Message, char.IsControl);
    }

    [Fact]
    public async Task A_dfp_with_a_non_matrix_profile_opens_on_srgb()
    {
        byte[][] profiles =
        [
            IccProfileBuilder.RgbTable(4).Build(),
            IccProfileBuilder.Gray(2.2).Build(),
            IccProfileBuilder.CmykTable(withB2A: true).Build(),
        ];
        foreach (byte[] icc in profiles)
        {
            string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.dfp");
            try
            {
                ColorProfileId saved;
                await using (var engine = NewEngine())
                {
                    var document = await NewDocument(engine);
                    var embedded = engine.Color.RegisterProfile(IccTestProfiles.SRgbPrimariesWithGamma(2.6));
                    var assign = await document.ExecuteAsync(new AssignProfileCommand(embedded), null, Ct);
                    Assert.True(assign.Succeeded, assign.Failure?.Message);
                    saved = document.CurrentRevision.Profile;
                    await engine.Documents.SaveAsync(document, path, ct: Ct);
                }
                ReplaceProfileEntry(path, icc);

                await using var reopened = NewEngine();
                var result = await reopened.Documents.OpenAsync(path, ct: Ct);

                Assert.Equal(saved, result.Document.CurrentRevision.Profile);
                Assert.Equal(ImportWarningKind.ProfileDiscarded, Assert.Single(result.Warnings).Kind);
                Assert.False(reopened.Color.TryGetProfile(saved, out _));
                Assert.False(reopened.Color.TryGetProfile(ColorProfile.Parse(icc).Id, out _));
                var key = new ColorTransformKey(saved, ColorProfile.SRgb.Id, PixelFormat.Bgra8);
                Assert.True(reopened.Color.GetTransform(key).IsIdentity);
            }
            finally
            {
                File.Delete(path);
            }
        }
    }

    [Fact]
    public async Task A_dfp_with_a_damaged_profile_entry_opens_on_srgb_with_a_warning()
    {
        byte[] icc = IccTestProfiles.SRgbPrimariesWithGamma(2.6);
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.dfp");
        try
        {
            await using (var engine = NewEngine())
            {
                var document = await NewDocument(engine);
                var assign = await document.ExecuteAsync(new AssignProfileCommand(engine.Color.RegisterProfile(icc)), null, Ct);
                Assert.True(assign.Succeeded, assign.Failure?.Message);
                await engine.Documents.SaveAsync(document, path, ct: Ct);
            }
            // The writer stores a profile uncompressed, so its bytes stand in the file and only the entry's CRC-32 tells
            // that one of them changed.
            byte[] file = await File.ReadAllBytesAsync(path, Ct);
            int start = file.AsSpan().IndexOf(icc);
            Assert.True(start >= 0);
            file[start + icc.Length - 1] ^= 1;
            await File.WriteAllBytesAsync(path, file, Ct);

            await using var reopened = NewEngine();
            var result = await reopened.Documents.OpenAsync(path, ct: Ct);

            Assert.Equal(ImportWarningKind.ProfileDiscarded, Assert.Single(result.Warnings).Kind);
            Assert.False(reopened.Color.TryGetProfile(result.Document.CurrentRevision.Profile, out _));
        }
        finally
        {
            File.Delete(path);
        }
    }

    // The container names its profile entry by the document's profile id, so the entry keeps its name and only its
    // bytes change: what a writer that accepted such a profile would have stored.
    private static void ReplaceProfileEntry(string dfp, byte[] icc)
    {
        using var zip = ZipFile.Open(dfp, ZipArchiveMode.Update);
        var entry = Assert.Single(zip.Entries, e => e.FullName.StartsWith("profiles/", StringComparison.Ordinal));
        string name = entry.FullName;
        entry.Delete();
        using var stream = zip.CreateEntry(name, CompressionLevel.NoCompression).Open();
        stream.Write(icc);
    }
}
