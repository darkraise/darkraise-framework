using System.IO.Compression;
using System.Text.Json.Nodes;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Primitives;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Ports;

public sealed class OpenWarningTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ARawFileOnANetworkPath_ReachesTheHostAsAWarningInWords()
    {
        const string Negative = @"\\server\share\x.nef";
        string path = Path.Combine(Path.GetTempPath(), $"df-open-warning-{Guid.NewGuid():N}.dfp");
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        try
        {
            var doc = await engine.Documents.CreateAsync(
                new SizeI(64, 64),
                72.0,
                ColorDepth.Bpc8,
                ColorProfileId.SRgb,
                BackgroundFill.White,
                Ct
            );
            await engine.Documents.SaveAsync(doc, path, ct: Ct);
            NameTheRawFile(path, Negative);

            var opened = await new EngineDocumentOpenPort(engine).OpenAsync(path, null, Ct);

            ImportWarning warning = Assert.Single(opened.Warnings, w => w.Kind == ImportWarningKind.DevelopSourceNotChecked);
            Assert.Equal(
                $"The develop source '{Negative}' was not checked, because this document names a network path for it: "
                    + "whether that negative is still there and unchanged is not known.",
                warning.Message
            );
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static void NameTheRawFile(string path, string negative)
    {
        using ZipArchive zip = ZipFile.Open(path, ZipArchiveMode.Update);
        ZipArchiveEntry entry = zip.GetEntry("manifest.json")!;
        JsonNode manifest;
        using (Stream read = entry.Open())
            manifest = JsonNode.Parse(read)!;
        manifest["develop"] = new JsonObject
        {
            ["source"] = new JsonObject
            {
                ["kind"] = "raw",
                ["path"] = negative,
                ["sha256"] = new string('a', 64),
            },
            ["baseLayerId"] = 1,
            ["schemaVersion"] = 1,
        };
        entry.Delete();
        using var writer = new StreamWriter(zip.CreateEntry("manifest.json").Open());
        writer.Write(manifest.ToJsonString());
    }
}
