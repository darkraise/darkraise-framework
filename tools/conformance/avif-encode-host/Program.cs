using System.Text.Json;
using Darkraise.Imaging.Testing;

// avif-encode-host --cases CASES.json --out DIR: for each case of the list (an object with an "id"), writes
// <id>.avif, <id>.y4m (the encoder's colour reconstruction, frames in order, avif_reference's y4m form) and
// <id>.alpha.y4m when the case has alpha, and prints one line {"id": id, "status": "Written"}. A case is
// {"id", "width", "height", "layout": "mono" | "420" | "422" | "444", "qindex" (0 codes a lossless frame), "depth" (8, 10 or 12; 8 when absent),
// "transform" (optional, "<size>:<type>" in the encoder's names: every block forced to that transform),
// "mode" (optional, "<mode>[:<angle delta>]" or "Filter:<filter intra mode>": every luma block forced to that mode),
// "block" (optional, "<block size>[:<transform depth>]": every superblock partitioned down to that block),
// "tx_type" (optional: every luma transform forced to that type), "skip" (optional bool: every block's skip_txfm),
// "uv_mode" (optional, "<uv mode>[:<angle delta>]" or "Cfl:<alpha U>:<alpha V>": every chroma block forced to that
// mode), "mixed" (optional int: a seed from which every block draws its mode info)};
// its samples are a gradient with hashed noise at the case's depth. A case with "input" ("rgb8", "rgb16" or "gray16")
// encodes that input through the codec's options instead: "quality", "lossless" (optional bool), "depth" (the coded
// depth of 16-bit input, optional), "layout" the subsampling of RGB input ("420", "422" or "444") and "speed"; its
// samples are the same gradient per channel at the input's depth.
// avif-encode-host --cases CASES.json --out DIR --sources ROOT: the avif-encode corpus's cases instead, each encoding
// its "files" (PNG paths under ROOT) through AvifRoundTrip.EncodeCase, with the same outputs.
// avif-encode-host --version: prints the .NET runtime version.
try
{
    switch (args)
    {
        case ["--version"]:
            Console.WriteLine(Environment.Version);
            return 0;
        case ["--cases", string corpusCases, "--out", string corpusOutput, "--sources", string root]:
            Directory.CreateDirectory(corpusOutput);
            using (var document = JsonDocument.Parse(File.ReadAllBytes(corpusCases)))
            {
                foreach (var row in document.RootElement.EnumerateArray())
                {
                    string id = row.GetProperty("id").GetString() ?? throw new InvalidOperationException("A case has no id.");
                    AvifRoundTripOutput encoded = AvifRoundTrip.EncodeCase(row, root);
                    File.WriteAllBytes(Path.Combine(corpusOutput, id + ".avif"), encoded.File);
                    File.WriteAllBytes(Path.Combine(corpusOutput, id + ".y4m"), encoded.Y4m);
                    if (encoded.AlphaY4m is not null)
                        File.WriteAllBytes(Path.Combine(corpusOutput, id + ".alpha.y4m"), encoded.AlphaY4m);
                    Console.WriteLine($"{{\"id\": \"{JsonEncodedText.Encode(id)}\", \"status\": \"Written\"}}");
                }
            }
            return 0;
        case ["--cases", string cases, "--out", string output]:
            Directory.CreateDirectory(output);
            using (var document = JsonDocument.Parse(File.ReadAllBytes(cases)))
            {
                foreach (var row in document.RootElement.EnumerateArray())
                {
                    string id = row.GetProperty("id").GetString() ?? throw new InvalidOperationException("A case has no id.");
                    int width = row.GetProperty("width").GetInt32();
                    int height = row.GetProperty("height").GetInt32();
                    int depth = row.TryGetProperty("depth", out JsonElement depthElement) ? depthElement.GetInt32() : 8;
                    bool graphic = row.TryGetProperty("content", out JsonElement content) && content.GetString() == "graphic";
                    string? input = row.TryGetProperty("input", out JsonElement inputElement) ? inputElement.GetString() : null;
                    int inputDepth = input == "rgb8" ? 8 : 16;
                    AvifRoundTripOutput encoded = input is not null
                        ? AvifRoundTrip.EncodeRgb(
                            width,
                            height,
                            input,
                            (channel, x, y) => graphic ? Graphic(channel, x, y, inputDepth) : Sample(channel, x, y, inputDepth),
                            row.GetProperty("quality").GetInt32(),
                            row.TryGetProperty("lossless", out JsonElement lossless) && lossless.GetBoolean(),
                            row.TryGetProperty("depth", out JsonElement codedDepth) ? codedDepth.GetInt32() : null,
                            row.GetProperty("layout").GetString() ?? "",
                            row.TryGetProperty("speed", out JsonElement rgbSpeed) ? rgbSpeed.GetInt32() : 6
                        )
                        : AvifRoundTrip.Encode(
                            width,
                            height,
                            row.GetProperty("layout").GetString() ?? "",
                            row.GetProperty("qindex").GetInt32(),
                            depth,
                            (plane, x, y) => graphic ? Graphic(plane, x, y, depth) : Sample(plane, x, y, depth),
                            row.TryGetProperty("transform", out JsonElement transform) ? transform.GetString() : null,
                            row.TryGetProperty("mode", out JsonElement mode) ? mode.GetString() : null,
                            row.TryGetProperty("block", out JsonElement block) ? block.GetString() : null,
                            row.TryGetProperty("tx_type", out JsonElement txType) ? txType.GetString() : null,
                            row.TryGetProperty("skip", out JsonElement skip) ? skip.GetBoolean() : null,
                            row.TryGetProperty("uv_mode", out JsonElement uvMode) ? uvMode.GetString() : null,
                            row.TryGetProperty("mixed", out JsonElement mixed) ? mixed.GetInt32() : null,
                            row.TryGetProperty("speed", out JsonElement speed) ? speed.GetInt32() : 6
                        );
                    File.WriteAllBytes(Path.Combine(output, id + ".avif"), encoded.File);
                    File.WriteAllBytes(Path.Combine(output, id + ".y4m"), encoded.Y4m);
                    Console.WriteLine($"{{\"id\": \"{JsonEncodedText.Encode(id)}\", \"status\": \"Written\"}}");
                }
            }
            return 0;
        default:
            Console.Error.WriteLine("usage: avif-encode-host --cases CASES.json --out DIR [--sources ROOT] | --version");
            return 64;
    }
}
catch (Exception error) when (error is IOException or JsonException or KeyNotFoundException or InvalidOperationException)
{
    Console.Error.WriteLine($"avif-encode-host: {error.Message}");
    return 1;
}

// The 8-bit gradient with noise scaled to the depth, its low bits filled from the same hash.
static int Sample(int plane, int x, int y, int depth)
{
    uint hash = (uint)(x * 73856093) ^ (uint)(y * 19349663) ^ (uint)((plane + 1) * 83492791);
    int value = ((x * 4) + (y * 2) + (plane * 64)) % 256 + (int)(hash >> 27) - 16;
    int extra = depth - 8;
    return (value << extra) | (int)(hash & ((1u << extra) - 1));
}

// Flat rectangles of a few levels with sharp edges and one thin line per 24 rows, scaled to the depth.
static int Graphic(int plane, int x, int y, int depth)
{
    uint cell = (uint)((x / 20) * 7919) ^ (uint)((y / 12) * 104729) ^ (uint)((plane + 1) * 1299709);
    int value = y % 24 == 0 ? 255 : (int)(cell % 5) * 60;
    return value << (depth - 8);
}
