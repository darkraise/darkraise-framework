using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Testing;

// png-encode-host --version: prints the .NET runtime version.
// png-encode-host <corpus-dir>: writes references/<id>.png for every case of <corpus-dir>/encode.json.
if (args is ["--version"])
{
    Console.WriteLine(Environment.Version);
    return 0;
}
if (args.Length != 1)
{
    Console.Error.WriteLine("usage: png-encode-host <corpus-dir> | --version");
    return 64;
}
string directory = args[0];
var registry = CodecRegistry.CreateDefault();
foreach (var row in PngEncodeCorpus.Load(directory).Cases)
{
    try
    {
        File.WriteAllBytes(Path.Combine(directory, row.Output), PngEncodeCorpus.Encode(directory, row, registry));
    }
    catch (ArgumentException error)
    {
        Console.Error.WriteLine($"{row.Id}: {error.Message}");
        return 1;
    }
}
return 0;
