using System.Text.Json;

namespace Darkraise.Tests.Remote.Behaviour;

// What tools/remote/offers.json records of one server. CI compares the record with the server before these tests run.
internal sealed record RecordedOffer(
    string Identification,
    IReadOnlyList<string> KeyExchanges,
    IReadOnlyList<string> HostKeys,
    IReadOnlyList<string> Ciphers,
    IReadOnlyList<string> Macs,
    bool IsStrict
)
{
    public static RecordedOffer Of(string server)
    {
        using JsonDocument record = JsonDocument.Parse(File.ReadAllText(RepositoryFiles.Path("tools/remote/offers.json")));
        JsonElement offer = record.RootElement.GetProperty(server);
        return new RecordedOffer(
            offer.GetProperty("identification").GetString()!,
            NamesOf(offer, "kex"),
            NamesOf(offer, "hostKeys"),
            NamesOf(offer, "ciphers"),
            NamesOf(offer, "macs"),
            offer.GetProperty("strictKex").GetBoolean()
        );
    }

    private static string[] NamesOf(JsonElement offer, string list) =>
        [.. offer.GetProperty(list).EnumerateArray().Select(static name => name.GetString()!)];
}
