using System.IO.Pipes;
using System.Security.Principal;
using Darkraise.Win32UI.Remote;

namespace Darkraise.Win32UI.Tests.Remote;

public sealed class PageantPipesTests
{
    // SHA-256 of 00 00 00 10, `Pageant` and nine zero bytes.
    private const string PlainSuffix = "2e9e7389b30cd8240bf15518e9a228d6537dc38d64b2070a189ca2fe5452d492";

    // Not the suffix of this computer.
    private const string OtherSuffix = "3e9e7389b30cd8240bf15518e9a228d6537dc38d64b2070a189ca2fe5452d492";

    [Theory]
    [InlineData("John")]
    [InlineData("John Doe.x")]
    [InlineData("john.doe")]
    [InlineData("x")]
    [InlineData("a:b*c?\"<d>|")]
    [InlineData("Jörg 山田")]
    public void A_pipe_of_Pageant_is_let_in_under_its_name_alone(string user)
    {
        string name = $"pageant.{user}.{PlainSuffix}";

        Assert.Equal([name], PageantPipes.Match([@"\\.\pipe\" + name], PlainSuffix));
    }

    [Theory]
    [InlineData("pageant./../../UNC/host/share/x." + PlainSuffix)]
    [InlineData("pageant./../../C:/x." + PlainSuffix)]
    [InlineData("pageant.a/b." + PlainSuffix)]
    [InlineData(@"pageant.\..\..\UNC\host\share\x." + PlainSuffix)]
    [InlineData(@"pageant.x\..\..\C:\x." + PlainSuffix)]
    [InlineData(@"pageant.a\b." + PlainSuffix)]
    [InlineData("pageant.." + PlainSuffix)]
    [InlineData("pageant." + PlainSuffix)]
    [InlineData("pageant.John." + OtherSuffix)]
    [InlineData("pageant.John." + PlainSuffix + ".x")]
    [InlineData("pageant.John" + PlainSuffix)]
    [InlineData("Pageant.John." + PlainSuffix)]
    [InlineData("xpageant.John." + PlainSuffix)]
    [InlineData("pageant.John.")]
    [InlineData("pageant.")]
    [InlineData("openssh-ssh-agent")]
    [InlineData("")]
    public void Any_other_name_is_refused(string name)
    {
        Assert.Empty(PageantPipes.Match([@"\\.\pipe\" + name], PlainSuffix));
    }

    // Not a table: the name of a test goes into a report in XML, which cannot hold these.
    [Fact]
    public void A_name_with_a_control_character_is_refused()
    {
        Assert.All(
            "\0\a\n\u001B\u007F\u0085",
            character => Assert.Empty(PageantPipes.Match([$@"\\.\pipe\pageant.a{character}b.{PlainSuffix}"], PlainSuffix))
        );
    }

    [Fact]
    public void A_path_that_is_no_pipe_is_refused()
    {
        string name = $"pageant.John.{PlainSuffix}";

        Assert.Empty(PageantPipes.Match([name, @"\\.\" + name, @"\\host\pipe\" + name, @"C:\" + name], PlainSuffix));
    }

    [Fact]
    public void Each_name_that_fits_is_found_in_the_order_of_the_paths()
    {
        string first = $"pageant.b.{PlainSuffix}";
        string second = $"pageant.a.{PlainSuffix}";
        string[] paths = [@"\\.\pipe\lsass", @"\\.\pipe\" + first, @"\\.\pipe\pageant.c." + OtherSuffix, @"\\.\pipe\" + second];

        Assert.Equal([first, second], PageantPipes.Match(paths, PlainSuffix));
    }

    [Fact]
    public void The_suffix_is_the_hash_of_the_block_as_an_SSH_string()
    {
        byte[] block = new byte[16];
        "Pageant"u8.CopyTo(block);

        Assert.Equal(PlainSuffix, PageantPipes.SuffixOf(block));
    }

    // Two programs find each other by it, so it does not depend on the call.
    [Fact]
    public void The_suffix_of_this_computer_stays_the_same()
    {
        string suffix = PageantPipes.Suffix();

        Assert.Equal(suffix, PageantPipes.Suffix());
        Assert.Matches("^[0-9a-f]{64}$", suffix);
        Assert.NotEqual(PlainSuffix, suffix);
    }

    [Fact]
    public async Task The_pipes_of_this_computer_are_searched_for_the_suffix()
    {
        string suffix = FakePageant.NewSuffix();
        string name = $"pageant.test {Guid.NewGuid()}.{suffix}";
        await using NamedPipeServerStream server = FakePageant.Serve(name);

        Assert.Equal([name], PageantPipes.Find(suffix));
        Assert.Empty(PageantPipes.Find(FakePageant.NewSuffix()));
    }

    [Fact]
    public async Task A_pipe_is_its_owners_and_nobody_elses()
    {
        CancellationToken token = TestContext.Current.CancellationToken;
        string name = FakePageant.NewPipeName();
        await using NamedPipeServerStream server = FakePageant.Serve(name);
        await using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        await client.ConnectAsync(5000, token);

        Assert.True(PageantPipes.IsOwnedBy(client, FakePageant.User));
        Assert.False(PageantPipes.IsOwnedBy(client, new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null)));
        Assert.False(PageantPipes.IsOwnedBy(client, new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null)));
        Assert.False(PageantPipes.IsOwnedBy(client, new SecurityIdentifier(WellKnownSidType.WorldSid, null)));
    }

    [Fact]
    public void The_user_is_the_one_that_this_program_runs_as()
    {
        Assert.Equal(FakePageant.User, PageantPipes.CurrentUser());
    }
}
