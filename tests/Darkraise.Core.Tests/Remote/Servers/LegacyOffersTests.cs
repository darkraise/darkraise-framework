using System.Text.Json;
using Darkraise.Remote.Ssh.Transport;
using Darkraise.Tests.Remote.Behaviour;

namespace Darkraise.Tests.Remote.Servers;

// The profile for old servers beside what the test servers offer. CI compares the record of their offers with the servers.
public sealed class LegacyOffersTests
{
    // An algorithm that no test server has would stand in the profile without ever having been used with a real one.
    [Fact]
    public void Every_algorithm_that_legacy_adds_is_offered_by_a_test_server()
    {
        SshAlgorithms legacy = SshAlgorithms.Legacy;
        RecordedOffer[] offers = [.. Services().Select(static service => RecordedOffer.Of(service.Id))];

        AssertOffered(
            legacy.KeyExchanges.Where(SshAlgorithms.IsLegacy).Select(SshAlgorithms.NameOf),
            offers.SelectMany(static offer => offer.KeyExchanges)
        );
        AssertOffered(
            legacy.Macs.Where(SshAlgorithms.IsLegacy).Select(SshAlgorithms.NameOf),
            offers.SelectMany(static offer => offer.Macs)
        );
        AssertOffered(
            legacy.HostKeys.Where(SshAlgorithms.IsLegacy).Select(SshAlgorithms.NameOf),
            offers.SelectMany(static offer => offer.HostKeys)
        );
    }

    // The label of a service decides which profile the tests connect to it with, so it has to agree with what the server offers.
    [Fact]
    public void Modern_reaches_every_server_but_those_with_the_legacy_label()
    {
        List<(string Id, bool IsLegacy)> services = Services();
        Assert.Contains(services, static service => service.IsLegacy);
        Assert.Contains(services, static service => !service.IsLegacy);

        foreach ((string id, bool isLegacy) in services)
        {
            KexLists server = ListsOf(RecordedOffer.Of(id));
            SshAlgorithms modern = SshAlgorithms.Modern;
            KexLists offer = KexLists.Offer(modern, [], KexLists.PlaceFor(modern, server));
            SshAlgorithmException? refused = null;
            try
            {
                KexNegotiation.Negotiate(offer, server);
            }
            catch (SshAlgorithmException exception)
            {
                refused = exception;
            }

            Assert.Equal((id, isLegacy), (id, refused is not null));
            Assert.Equal((id, isLegacy), (id, refused?.LegacyWouldHelp ?? false));
            Assert.Equal((id, true), (id, KexNegotiation.Reaches(SshAlgorithms.Legacy, server)));
        }
    }

    private static void AssertOffered(IEnumerable<string> algorithms, IEnumerable<string> offered)
    {
        string[] names = [.. algorithms];
        Assert.NotEmpty(names);
        Assert.Empty(names.Except(offered));
    }

    private static KexLists ListsOf(RecordedOffer offer) =>
        new()
        {
            KeyExchanges = offer.KeyExchanges,
            HostKeys = offer.HostKeys,
            CiphersToServer = offer.Ciphers,
            CiphersToClient = offer.Ciphers,
            MacsToServer = offer.Macs,
            MacsToClient = offer.Macs,
        };

    // The test servers of the compose file, which is JSON, and whether their label says that they are old.
    private static List<(string Id, bool IsLegacy)> Services()
    {
        using JsonDocument compose = JsonDocument.Parse(File.ReadAllText(RepositoryFiles.Path("tools/remote/compose.yml")));
        List<(string Id, bool IsLegacy)> services = [];
        foreach (JsonProperty service in compose.RootElement.GetProperty("services").EnumerateObject())
        {
            bool isLegacy =
                service.Value.GetProperty("labels").TryGetProperty("darkraise.profile", out JsonElement profile)
                && profile.ValueEquals("legacy");
            services.Add((service.Name, isLegacy));
        }

        return services;
    }
}
