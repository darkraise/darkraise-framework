namespace Darkraise.Tests.Win32UI.Showcase;

using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIShowcase.DataManager;

/// <summary>
/// The Northwind directory seed (spec §4): 42 users, the eight mockup rows verbatim, the stated
/// role/status distributions, and byte-for-byte relative-time labels from the frozen anchor.
/// </summary>
[Collection("ThemeManager")]
public class DataManagerSeedTests
{
    [Fact]
    public void Seed_HasExactlyFortyTwoUsers()
    {
        Assert.Equal(42, DataManagerSeed.CreateUsers().Count);
    }

    [Fact]
    public void Seed_IsDeterministic_AcrossCalls()
    {
        var a = DataManagerSeed.CreateUsers();
        var b = DataManagerSeed.CreateUsers();

        Assert.Equal(a.Count, b.Count);
        for (int i = 0; i < a.Count; i++)
        {
            Assert.Equal(a[i].Name, b[i].Name);
            Assert.Equal(a[i].Email, b[i].Email);
            Assert.Equal(a[i].Role, b[i].Role);
            Assert.Equal(a[i].Status, b[i].Status);
            Assert.Equal(a[i].LastActiveUtc, b[i].LastActiveUtc);
        }
    }

    [Fact]
    public void Seed_ReturnsAFreshMutableList_EachCall()
    {
        var a = DataManagerSeed.CreateUsers();
        a[0].Name = "Mutated";
        var b = DataManagerSeed.CreateUsers();

        Assert.NotEqual("Mutated", b[0].Name);
    }

    [Fact]
    public void Seed_NamesAreUnique()
    {
        var names = DataManagerSeed.CreateUsers().Select(u => u.Name).ToList();
        Assert.Equal(names.Count, names.Distinct().Count());
    }

    [Fact]
    public void Seed_EmailsAreFirstDotLastAtNorthwind()
    {
        var amara = DataManagerSeed.CreateUsers().Single(u => u.Name == "Amara Diallo");
        Assert.Equal("amara.diallo@northwind.dev", amara.Email);
    }

    [Theory]
    [InlineData("Amara Diallo", UserRole.Admin, UserStatus.Active, "2 minutes ago")]
    [InlineData("Jonas Weber", UserRole.Editor, UserStatus.Active, "1 hour ago")]
    [InlineData("Mai Tran", UserRole.Editor, UserStatus.Active, "3 days ago")]
    [InlineData("Priya Natarajan", UserRole.Viewer, UserStatus.Invited, "—")]
    [InlineData("Tomas Herrera", UserRole.Editor, UserStatus.Active, "Yesterday")]
    [InlineData("Grace Kim", UserRole.Admin, UserStatus.Active, "4 days ago")]
    [InlineData("Louis Moreau", UserRole.Viewer, UserStatus.Suspended, "May 28")]
    [InlineData("Sofia Ricci", UserRole.Editor, UserStatus.Deactivated, "Jun 30")]
    public void Seed_MockupUsers_AreVerbatim_WithByteForByteLabels(
        string name,
        UserRole role,
        UserStatus status,
        string label
    )
    {
        var user = DataManagerSeed.CreateUsers().Single(u => u.Name == name);

        Assert.Equal(role, user.Role);
        Assert.Equal(status, user.Status);
        Assert.Equal(label, DataManagerSeed.RelativeLabel(user.LastActiveUtc));
    }

    [Fact]
    public void Seed_RoleDistribution_MatchesTheSpec()
    {
        var users = DataManagerSeed.CreateUsers();
        Assert.Equal(6, users.Count(u => u.Role == UserRole.Admin));
        Assert.Equal(18, users.Count(u => u.Role == UserRole.Editor));
        Assert.Equal(18, users.Count(u => u.Role == UserRole.Viewer));
    }

    [Fact]
    public void Seed_StatusDistribution_MatchesTheSpec()
    {
        var users = DataManagerSeed.CreateUsers();
        Assert.Equal(31, users.Count(u => u.Status == UserStatus.Active));
        Assert.Equal(4, users.Count(u => u.Status == UserStatus.Invited));
        Assert.Equal(4, users.Count(u => u.Status == UserStatus.Suspended));
        Assert.Equal(3, users.Count(u => u.Status == UserStatus.Deactivated));
    }

    [Fact]
    public void Seed_NullLastActive_IsExactlyTheInvitedUsers()
    {
        var users = DataManagerSeed.CreateUsers();
        Assert.All(users, u => Assert.Equal(u.Status == UserStatus.Invited, u.LastActiveUtc is null));
    }

    [Fact]
    public void Seed_DatedUsers_FallWithinNinetyDaysBeforeTheAnchor()
    {
        var users = DataManagerSeed.CreateUsers();
        foreach (var u in users.Where(u => u.LastActiveUtc is not null))
        {
            Assert.True(u.LastActiveUtc!.Value <= DataManagerSeed.Anchor);
            Assert.True(u.LastActiveUtc!.Value >= DataManagerSeed.Anchor.AddDays(-90));
        }
    }

    [Fact]
    public void RelativeLabel_BoundaryCases()
    {
        Assert.Equal("—", DataManagerSeed.RelativeLabel(null));
        Assert.Equal("Just now", DataManagerSeed.RelativeLabel(DataManagerSeed.Anchor.AddSeconds(-20)));
        Assert.Equal("1 minute ago", DataManagerSeed.RelativeLabel(DataManagerSeed.Anchor.AddMinutes(-1)));
        Assert.Equal("59 minutes ago", DataManagerSeed.RelativeLabel(DataManagerSeed.Anchor.AddMinutes(-59)));
        Assert.Equal("Yesterday", DataManagerSeed.RelativeLabel(DataManagerSeed.Anchor.AddDays(-1)));
        Assert.Equal("5 days ago", DataManagerSeed.RelativeLabel(DataManagerSeed.Anchor.AddDays(-5)));
    }

    [Fact]
    public void RangeLabel_FormatsTheDefaultWindow()
    {
        Assert.Equal(
            "Apr 6 – Jul 6, 2026",
            DataManagerSeed.RangeLabel(DataManagerSeed.RangeDefaultStart, DataManagerSeed.RangeDefaultEnd)
        );
    }

    [Fact]
    public void StatusDotColor_MapsPerSpec()
    {
        ThemeManager.Initialize();
        var t = ThemeManager.Current;
        Assert.Equal(t.Success.Base, DataManagerSeed.StatusDotColor(t, UserStatus.Active));
        Assert.Equal(t.Info.Base, DataManagerSeed.StatusDotColor(t, UserStatus.Invited));
        Assert.Equal(t.Warning.Base, DataManagerSeed.StatusDotColor(t, UserStatus.Suspended));
        Assert.Equal(t.ForegroundSubtle, DataManagerSeed.StatusDotColor(t, UserStatus.Deactivated));
    }
}
