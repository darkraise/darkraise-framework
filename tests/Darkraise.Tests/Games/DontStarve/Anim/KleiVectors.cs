namespace Darkraise.Tests.Games.DontStarve.Anim;

using System.Text.Json;

/// <summary>Oracle vectors produced once by Fixtures/generate_klei_vectors.py with Klei's own Python 2.7 + PIL 1.1.7.</summary>
internal static class KleiVectors
{
    public static JsonDocument Load(string file)
    {
        using var stream =
            typeof(KleiVectors).Assembly.GetManifestResourceStream("Darkraise.Tests.DstAnim." + file)
            ?? throw new InvalidOperationException($"fixture {file} is not embedded");
        return JsonDocument.Parse(stream);
    }

    public static byte[] Bytes(JsonElement e, string name) => Convert.FromBase64String(e.GetProperty(name).GetString()!);

    public static int Int(JsonElement e, string name) => e.GetProperty(name).GetInt32();
}
