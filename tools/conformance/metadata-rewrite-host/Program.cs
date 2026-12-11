using System.Text.Json;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Testing;
using Darkraise.IO;

// metadata-rewrite-host --rewrite SRC OUT EDIT.json [--replace-unreadable]: rewrites SRC's metadata into OUT through
// MetadataWriter.Rewrite. EDIT.json is MetadataEditJson's form (tests/Darkraise.Imaging.Testing/MetadataRewriteCorpus.cs).
// Exit 0 prints the MetadataWriteResult as one JSON object; exit 1 prints "<exception type>: <message>" and leaves no
// OUT.
// metadata-rewrite-host --cases DIR: runs every rewrite case of DIR/encode.json (sources relative to DIR's parent, the
// conformance root) and prints "<id> <sha256>" lines, the hash in the case's mode.
// metadata-rewrite-host --blocks-to-jpeg SRC OUT: writes MetadataRewriteCorpus.BlocksToJpeg of SRC's ToBlocks() to OUT.
switch (args)
{
    case ["--rewrite", var sourcePath, var outputPath, var editPath, .. var rest] when rest is [] or ["--replace-unreadable"]:
        return Rewrite(sourcePath, outputPath, editPath, rest.Length == 1);
    case ["--cases", var directory]:
        foreach (MetadataRewriteCase row in MetadataRewriteCorpus.Load(Path.Combine(directory, "encode.json")))
        {
            string root = Path.GetDirectoryName(Path.GetFullPath(directory))!;
            byte[] output = MetadataRewriteCorpus.Run(row, Path.Combine(root, row.Source)).Output;
            Console.WriteLine($"{row.Id} {MetadataRewriteCorpus.Hash(output, row.HashMode)}");
        }

        return 0;
    case ["--blocks-to-jpeg", var sourcePath, var outputPath]:
        return Guarded(
            outputPath,
            temporary =>
            {
                using IByteSource source = ByteSource.FromFile(sourcePath);
                File.WriteAllBytes(temporary, MetadataRewriteCorpus.BlocksToJpeg(MetadataReader.Read(source).ToBlocks()));
                return "{}";
            }
        );
    default:
        Console.Error.WriteLine(
            "usage: metadata-rewrite-host --rewrite SRC OUT EDIT.json [--replace-unreadable] | --cases DIR | --blocks-to-jpeg SRC OUT"
        );
        return 2;
}

static int Rewrite(string sourcePath, string outputPath, string editPath, bool replaceUnreadable) =>
    Guarded(
        outputPath,
        temporary =>
        {
            MetadataEdit edit;
            using (var document = JsonDocument.Parse(File.ReadAllBytes(editPath)))
            {
                edit = MetadataEditJson.Parse(document.RootElement);
            }

            using IByteSource source = ByteSource.FromFile(sourcePath);
            using var output = File.Create(temporary);
            return ResultJson.Write(
                MetadataWriter.Rewrite(
                    source,
                    output,
                    edit,
                    new MetadataWriteOptions { ReplaceUnreadableBlocks = replaceUnreadable }
                )
            );
        }
    );

// Writes OUT through a temporary file: exit 0 prints write's JSON, exit 1 prints the failure and leaves no OUT.
static int Guarded(string outputPath, Func<string, string> write)
{
    string temporary = outputPath + ".partial";
    try
    {
        File.Delete(outputPath);
        string json = write(temporary);
        File.Move(temporary, outputPath, overwrite: true);
        Console.WriteLine(json);
        return 0;
    }
#pragma warning disable CA1031 // Every failure is reported as the host's exit 1.
    catch (Exception e)
#pragma warning restore CA1031
    {
        if (File.Exists(temporary))
        {
            File.Delete(temporary);
        }

        Console.WriteLine($"{e.GetType().FullName}: {e.Message}");
        return 1;
    }
}

internal static class ResultJson
{
    public static string Write(MetadataWriteResult result)
    {
        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream))
        {
            json.WriteStartObject();
            json.WriteString("blocksWritten", result.BlocksWritten.ToString());
            json.WriteString("blocksMapped", result.BlocksMapped.ToString());
            json.WriteStartArray("unplacedProperties");
            foreach (string property in result.UnplacedProperties)
            {
                json.WriteStringValue(property);
            }

            json.WriteEndArray();
            if (result.MakerNote is { } note)
            {
                json.WriteString("makerNote", note.ToString());
            }
            else
            {
                json.WriteNull("makerNote");
            }

            json.WriteString("replacedBlocks", result.ReplacedBlocks.ToString());
            json.WriteStartArray("warnings");
            foreach (var warning in result.Warnings)
            {
                json.WriteStartObject();
                json.WriteString("kind", warning.Kind.ToString());
                json.WriteNumber("offset", warning.Offset);
                json.WriteString("exceptionType", warning.ExceptionType);
                json.WriteString("message", warning.Message);
                json.WriteEndObject();
            }

            json.WriteEndArray();
            json.WriteEndObject();
        }

        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }
}
