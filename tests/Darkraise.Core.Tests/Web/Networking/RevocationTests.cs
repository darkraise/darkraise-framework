using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Darkraise.Web.Networking;

namespace Darkraise.Tests.Web.Networking;

[Trait("Category", "Webview")]
public sealed class RevocationTests : IDisposable
{
    private const string List = "http://lists.example/a.crl";

    private static readonly ListPlace Place = new(List, false);

    private readonly TestAuthority _authority = new();

    public void Dispose() => _authority.Dispose();

    [Fact]
    public async Task A_revoked_certificate_is_refused_and_the_list_is_read_once()
    {
        await using PageSites sites = Sites();
        sites.Serve("lists.example", _ => PageSites.Reply(200, _authority.ListOf(2, 9)));

        using NetworkResponse good = await sites.GetAsync("https://good.example/");
        using NetworkResponse bad = await sites.GetAsync("https://bad.example/");
        using NetworkResponse again = await sites.GetAsync("https://bad.example/a");

        Assert.Equal(200, good.Status);
        Assert.Equal((NetworkFailure.Certificate, "The certificate of bad.example was revoked."), (bad.Failure, bad.Reason));
        Assert.Equal(NetworkFailure.Certificate, again.Failure);
        Assert.Equal(["lists.example GET /a.crl", "good.example GET /"], sites.Asked.Select(ask => $"{ask.Host} {ask.Line}"));
        Assert.Null(sites.Asked.First().Header("Referer"));
    }

    [Fact]
    public async Task A_public_name_that_leads_to_the_local_network_is_checked()
    {
        await using PageSites sites = Sites();
        sites.Serve("lists.example", _ => PageSites.Reply(200, _authority.ListOf(2)));
        Serve(sites, "near.example", 2, "192.168.0.7");

        using NetworkResponse answer = await sites.GetAsync("https://near.example/");

        Assert.Equal(
            (NetworkFailure.Certificate, "The certificate of near.example was revoked."),
            (answer.Failure, answer.Reason)
        );
    }

    [Theory]
    [InlineData(false, "CN=Office Root, O=Example", true)]
    [InlineData(true, "CN=Office Root, O=Example", false)]
    [InlineData(null, "CN=Office Root, O=Example", false)]
    [InlineData(false, "CN=Microsoft RSA Root Certificate Authority 2017, O=Microsoft Corporation, C=US", false)]
    public void An_authority_is_the_users_only_where_the_system_says_so(bool? isNamed, string subject, bool expected) =>
        Assert.Equal(expected, PageNetworkSeams.IsAddedToWindows(isNamed, subject));

    [Fact]
    public async Task No_list_is_read_unless_the_host_program_wants_it_and_the_system_trusts_the_server()
    {
        await using PageSites sites = Sites();
        sites.Options.ChecksRevocation = false;
        sites.Serve("lists.example", _ => PageSites.Reply(200, _authority.ListOf(2)));
        using var stranger = new TestAuthority();
        sites.Serve(
            "evil.example",
            _ => PageSites.Reply(200),
            tls: true,
            certificate: stranger.Issue("evil.example", list: List)
        );
        Serve(sites, "home.lan", 2, "192.168.0.7");

        using NetworkResponse unasked = await sites.GetAsync("https://bad.example/");
        sites.Network.ChecksRevocation = true;
        using NetworkResponse untrusted = await sites.GetAsync("https://evil.example/");
        using NetworkResponse local = await sites.GetAsync("https://home.lan/");
        sites.Restart();
        sites.Options.ChecksRevocation = true;
        sites.AddedAuthorities.Add(_authority.Certificate);
        using NetworkResponse ofUser = await sites.GetAsync("https://bad.example/");

        Assert.Equal((200, 200, 200), (unasked.Status, local.Status, ofUser.Status));
        Assert.Equal(NetworkFailure.Certificate, untrusted.Failure);
        Assert.DoesNotContain(sites.Asked, ask => ask.Host == "lists.example");
    }

    [Fact]
    public async Task A_slow_list_holds_nobody_up_for_long_and_counts_once_it_is_there()
    {
        var clock = new ManualClock();
        await using PageSites sites = Sites(clock);
        Serve(sites, "other.example", 2);
        sites.Serve("lists.example", _ => PageSites.Reply(200, _authority.ListOf(2)));
        sites.Hold("lists.example/a.crl");

        Task<NetworkResponse> first = sites.GetAsync("https://good.example/");
        await Until(() => sites.Asked.Any(ask => ask.Host == "lists.example"));
        await Task.Delay(50);
        Assert.False(first.IsCompleted);
        await Until(() =>
        {
            clock.Advance(TimeSpan.FromMilliseconds(100));
            return first.IsCompleted;
        });
        using NetworkResponse late = await first;
        // The list has had its time: nobody waits for it again.
        using NetworkResponse bad = await sites.GetAsync("https://bad.example/");
        sites.LetGo("lists.example/a.crl");
        NetworkResponse? other = null;
        await Until(() =>
        {
            other?.Dispose();
            // A connection that was made already goes on.
            sites.Restart();
            other = sites.GetAsync("https://other.example/").Result;
            return other.Failure == NetworkFailure.Certificate;
        });

        Assert.Equal((200, 200), (late.Status, bad.Status));
        other!.Dispose();
    }

    [Fact]
    public async Task A_list_leads_neither_to_the_local_network_nor_to_https()
    {
        await using PageSites sites = Sites();
        int asked = 0;
        sites.Serve(
            "lists.example",
            _ =>
                PageSites.Reply(302, "", ++asked == 1 ? "Location: http://router.lan/reboot" : "Location: https://good.example/b")
        );
        sites.Serve("router.lan", _ => PageSites.Reply(200), address: "192.168.0.1");

        using NetworkResponse first = await sites.GetAsync("https://good.example/");
        sites.Restart();
        using NetworkResponse second = await sites.GetAsync("https://good.example/");

        Assert.Equal((200, 200, 2), (first.Status, second.Status, asked));
        Assert.DoesNotContain(sites.Asked, ask => ask.Host == "router.lan" || ask.Target == "/b");
    }

    [Fact]
    public void A_list_counts_when_the_authority_signed_it_and_it_is_not_old()
    {
        using var stranger = new TestAuthority();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        byte[] bytes = _authority.ListOf(2, 200);

        RevocationList list = RevocationList.Read(bytes, _authority.Certificate, Place, now)!;

        Assert.Equal((2, true, true, false), (list.Count, list.Contains([2]), list.Contains([0, 200]), list.Contains([3])));
        Assert.Equal(0, RevocationList.Read(_authority.ListOf(), _authority.Certificate, Place, now)!.Count);
        // The names of the two are the same, and only the key tells them apart.
        Assert.Null(RevocationList.Read(bytes, stranger.Certificate, Place, now));
        Assert.Null(RevocationList.Read(bytes, _authority.Certificate, Place, now.AddDays(2)));
        Assert.Null(RevocationList.Read(bytes.AsMemory(0, bytes.Length / 2), _authority.Certificate, Place, now));
        Assert.Null(RevocationList.Read("<html>"u8.ToArray(), _authority.Certificate, Place, now));
    }

    [Theory]
    // Of the certificates of other authorities too; of those of servers alone.
    [InlineData("2.5.29.28", true, 0x84, false, false)]
    [InlineData("2.5.29.28", false, 0x84, false, false)]
    [InlineData("2.5.29.28", true, 0x81, false, true)]
    [InlineData("2.5.29.28", true, 0x81, true, false)]
    // Of those of authorities alone; for some of the reasons; of attributes; of what there is not.
    [InlineData("2.5.29.28", true, 0x82, false, false)]
    [InlineData("2.5.29.28", true, 0x82, true, true)]
    [InlineData("2.5.29.28", true, 0x83, false, false)]
    [InlineData("2.5.29.28", true, 0x85, false, false)]
    [InlineData("2.5.29.28", true, 0x86, false, false)]
    // A list of changes.
    [InlineData("2.5.29.27", true, 0x81, false, false)]
    [InlineData("2.5.29.99", false, 0x81, false, true)]
    public void A_list_that_may_mean_something_else_is_no_list(
        string extension,
        bool isCritical,
        byte tag,
        bool isOfAuthority,
        bool expected
    )
    {
        byte[] list = Signed(extension, isCritical, [0x30, 3, tag, 1, 0xff]);

        var place = new ListPlace(List, isOfAuthority);
        Assert.Equal(
            expected,
            RevocationList.Read(list, _authority.Certificate, place, DateTimeOffset.UtcNow)?.Contains([5]) == true
        );
    }

    [Theory]
    [InlineData("http://lists.example/a.crl", true)]
    [InlineData("http://lists.example/b.crl", false)]
    public void A_part_of_a_list_is_for_the_certificates_that_name_it(string address, bool expected)
    {
        var scope = new AsnWriter(AsnEncodingRules.DER);
        using (scope.PushSequence())
        using (scope.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 0)))
        using (scope.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 0)))
            foreach (string name in (string[])["http://mirror.example/a.crl", address])
                scope.WriteCharacterString(UniversalTagNumber.IA5String, name, new Asn1Tag(TagClass.ContextSpecific, 6));
        byte[] list = Signed("2.5.29.28", true, scope.Encode());

        Assert.Equal(expected, RevocationList.Read(list, _authority.Certificate, Place, DateTimeOffset.UtcNow) is not null);
    }

    [Theory]
    [InlineData(1, 2, false)]
    [InlineData(5, 2, true)]
    [InlineData(1, 7, true)]
    public async Task Each_certificate_of_a_chain_is_in_the_list_of_the_one_above_it(byte server, byte middle, bool expected)
    {
        using var root = new TestAuthority(isRsa: true);
        using var below = new TestAuthority(root, "Below", middle, "http://root.example/r.crl");
        using X509Certificate2 certificate = below.Issue("wiki.example", serial: server, list: List);
        var lists = new RevocationLists(
            (address, _) => Task.FromResult<ReadOnlyMemory<byte>?>(address == List ? below.ListOf(5) : root.ListOf(7)),
            TimeProvider.System
        );

        Assert.Equal(new ListPlace("http://root.example/r.crl", true), RevocationList.PlaceOf(below.Certificate));
        Assert.Equal(expected, await lists.HasRevokedAsync([certificate, below.Certificate, root.Certificate], default));
    }

    [Fact]
    public async Task A_list_serves_until_the_next_one_is_there_or_it_ends()
    {
        var clock = new ManualClock();
        using X509Certificate2 bad = _authority.Issue("bad.example", serial: 2, list: List);
        byte[] first = _authority.ListOf(clock.GetUtcNow().AddDays(7), 2);
        int asked = 0;
        Task<ReadOnlyMemory<byte>?> answer = Task.FromResult<ReadOnlyMemory<byte>?>(first);
        var lists = new RevocationLists(
            (_, _) =>
            {
                Interlocked.Increment(ref asked);
                return answer;
            },
            clock
        );
        Assert.True(await IsRevokedAsync());

        var slow = new TaskCompletionSource<ReadOnlyMemory<byte>?>();
        answer = slow.Task;
        clock.Advance(TimeSpan.FromHours(12));
        Assert.True(await IsRevokedAsync());
        await Until(() => asked == 2);
        slow.SetResult(null);
        Assert.True(await IsRevokedAsync());
        Assert.Equal(2, asked);

        answer = Task.FromResult<ReadOnlyMemory<byte>?>(_authority.ListOf(clock.GetUtcNow().AddDays(7), 9));
        clock.Advance(TimeSpan.FromMinutes(10));
        await Until(() => !IsRevokedAsync().Result);

        answer = Task.FromResult<ReadOnlyMemory<byte>?>(first);
        clock.Advance(TimeSpan.FromHours(12));
        await Until(() => IsRevokedAsync().Result);
        answer = Task.FromResult<ReadOnlyMemory<byte>?>(null);
        clock.Advance(TimeSpan.FromDays(7));
        Assert.False(await IsRevokedAsync());

        Task<bool> IsRevokedAsync() =>
            lists.HasRevokedAsync([bad, _authority.Certificate], default).WaitAsync(TimeSpan.FromSeconds(20));
    }

    private PageSites Sites(TimeProvider? clock = null)
    {
        var sites = new PageSites
        {
            TrustsServers = false,
            Authorities = [_authority.Certificate],
            Time = clock ?? TimeProvider.System,
        };
        sites.Options.ChecksRevocation = true;
        Serve(sites, "good.example", 1);
        Serve(sites, "bad.example", 2);
        return sites;
    }

    private void Serve(PageSites sites, string host, byte serial, string? address = null) =>
        sites.Serve(
            host,
            _ => PageSites.Reply(200),
            tls: true,
            address: address,
            certificate: _authority.Issue(host, serial: serial, list: List)
        );

    private static async Task Until(Func<bool> isDone)
    {
        for (int i = 0; i < 1000 && !isDone(); i++)
            await Task.Delay(10);
        Assert.True(isDone());
    }

    // What the builder of .NET does not write: a list of serial number 5 with an extension.
    private byte[] Signed(string extension, bool isCritical, byte[] value)
    {
        using ECDsa key = _authority.Certificate.GetECDsaPrivateKey()!;
        var list = new AsnWriter(AsnEncodingRules.DER);
        using (list.PushSequence())
        {
            list.WriteInteger(1);
            WriteAlgorithm(list);
            list.WriteEncodedValue(_authority.Certificate.SubjectName.RawData);
            list.WriteUtcTime(DateTimeOffset.UtcNow.AddDays(-1));
            list.WriteUtcTime(DateTimeOffset.UtcNow.AddDays(1));
            using (list.PushSequence())
            using (list.PushSequence())
            {
                list.WriteInteger(5);
                list.WriteUtcTime(DateTimeOffset.UtcNow.AddDays(-1));
            }
            using (list.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 0)))
            using (list.PushSequence())
            using (list.PushSequence())
            {
                list.WriteObjectIdentifier(extension);
                if (isCritical)
                    list.WriteBoolean(true);
                list.WriteOctetString(value);
            }
        }
        byte[] signed = list.Encode();
        var whole = new AsnWriter(AsnEncodingRules.DER);
        using (whole.PushSequence())
        {
            whole.WriteEncodedValue(signed);
            WriteAlgorithm(whole);
            whole.WriteBitString(key.SignData(signed, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence));
        }
        return whole.Encode();

        static void WriteAlgorithm(AsnWriter writer)
        {
            using (writer.PushSequence())
                writer.WriteObjectIdentifier("1.2.840.10045.4.3.2");
        }
    }
}
