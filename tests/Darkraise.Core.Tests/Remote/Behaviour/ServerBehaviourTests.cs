using Darkraise.Remote.Testing;

namespace Darkraise.Tests.Remote.Behaviour;

[Trait("Category", "RemoteServer")]
[Collection("RemoteServers")]
public class ServerBehaviourTests
{
    [Theory(Timeout = 60000)]
    [MemberData(nameof(AnnouncedServers.Ids), MemberType = typeof(AnnouncedServers))]
    public async Task Server_sends_its_identification(string server)
    {
        RemoteServer announced = AnnouncedServers.Get(server);

        string line = await ServerProbe.ReadIdentificationAsync(
            announced,
            cancellationToken: TestContext.Current.CancellationToken
        );

        Assert.True(
            ServerProbe.Matches(announced, line),
            $"{announced.Id} ({announced.Software} {announced.Version}) sent {line}"
        );
    }
}
