using System.Text.Json;

// avif-encode-host --cases CASES.json --out DIR: for each case of the list (an object with an "id"), writes
// <id>.avif, <id>.y4m (the encoder's colour reconstruction, frames in order, avif_reference's y4m form) and
// <id>.alpha.y4m when the case has alpha, and prints one line {"id": id, "status": "Written" | "NotBuilt"}.
// The encoder does not exist yet: every case is NotBuilt.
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
                    var id = row.GetProperty("id").GetString();
                    Console.WriteLine($"{{\"id\": \"{JsonEncodedText.Encode(id ?? "")}\", \"status\": \"NotBuilt\"}}");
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
