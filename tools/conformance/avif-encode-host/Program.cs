using System.Text.Json;
using Darkraise.Imaging.Testing;

// avif-encode-host --cases CASES.json --out DIR: for each case of the list (an object with an "id"), writes
// <id>.avif, <id>.y4m (the encoder's colour reconstruction, frames in order, avif_reference's y4m form) and
// <id>.alpha.y4m when the case has alpha, and prints one line {"id": id, "status": "Written"}. A case is
// {"id", "width", "height", "layout": "mono" | "420" | "444", "qindex"}; its samples are a gradient with hashed noise.
// avif-encode-host --version: prints the .NET runtime version.
try
{
    switch (args)
    {
        case ["--version"]:
            Console.WriteLine(Environment.Version);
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
                    AvifRoundTripOutput encoded = AvifRoundTrip.Encode(
                        width,
                        height,
                        row.GetProperty("layout").GetString() ?? "",
                        row.GetProperty("qindex").GetInt32(),
                        Sample
                    );
                    File.WriteAllBytes(Path.Combine(output, id + ".avif"), encoded.File);
                    File.WriteAllBytes(Path.Combine(output, id + ".y4m"), encoded.Y4m);
                    Console.WriteLine($"{{\"id\": \"{JsonEncodedText.Encode(id)}\", \"status\": \"Written\"}}");
                }
            }
            return 0;
        default:
            Console.Error.WriteLine("usage: avif-encode-host --cases CASES.json --out DIR | --version");
            return 64;
    }
}
catch (Exception error) when (error is IOException or JsonException or KeyNotFoundException or InvalidOperationException)
{
    Console.Error.WriteLine($"avif-encode-host: {error.Message}");
    return 1;
}

static int Sample(int plane, int x, int y)
{
    uint hash = (uint)(x * 73856093) ^ (uint)(y * 19349663) ^ (uint)((plane + 1) * 83492791);
    return ((x * 4) + (y * 2) + (plane * 64)) % 256 + (int)(hash >> 27) - 16;
}
