namespace Darkraise.Win32UIShowcase.DataManager;

using System.Globalization;

public enum UserRole
{
    Admin,
    Editor,
    Viewer,
}

public enum UserStatus
{
    Active,
    Invited,
    Suspended,
    Deactivated,
}

/// <summary>
/// One directory row (spec §4). Mutable so inline grid edits and dialog saves write back in
/// place — the grid paints from the live object each frame.
/// </summary>
public sealed class User
{
    public required string Name { get; set; }
    public required string Email { get; set; }
    public UserRole Role { get; set; }
    public UserStatus Status { get; set; }

    /// <summary>Last-active timestamp; <c>null</c> means an invited user that never signed in (renders "—").</summary>
    public DateTime? LastActiveUtc { get; set; }
}

/// <summary>
/// Deterministic seed for the Northwind admin directory (spec §4): the eight mockup users
/// verbatim plus 34 generated from a fixed <see cref="Random"/> seed and fixed name tables.
/// A frozen clock anchor makes every relative-time label reproduce byte-for-byte in captures —
/// no wall-clock reads, no network, no ambient randomness beyond the seeded generator.
/// </summary>
public static class DataManagerSeed
{
    /// <summary>Frozen "now" (spec §4): the mockup's "Apr 6 – Jul 6, 2026" window ends here.</summary>
    public static readonly DateTime Anchor = new(2026, 7, 6, 14, 0, 0, DateTimeKind.Unspecified);

    /// <summary>The mockup's default date-range window (spec §5). Shown as the trigger label at boot.</summary>
    public static readonly DateTime RangeDefaultStart = new(2026, 4, 6);
    public static readonly DateTime RangeDefaultEnd = new(2026, 7, 6);

    public const int TotalUsers = 42;
    private const string Domain = "northwind.dev";

    /// <summary>Builds the full 42-user directory. A fresh list each call — callers own and mutate it.</summary>
    public static List<User> CreateUsers()
    {
        var users = new List<User>(TotalUsers);
        users.AddRange(MockupUsers());
        users.AddRange(GeneratedUsers());
        return users;
    }

    // The eight rows shown in the design mockup, seeded exactly (spec §4).
    private static IEnumerable<User> MockupUsers() =>
        [
            Make("Amara Diallo", UserRole.Admin, UserStatus.Active, Anchor.AddMinutes(-2)),
            Make("Jonas Weber", UserRole.Editor, UserStatus.Active, Anchor.AddHours(-1)),
            Make("Mai Tran", UserRole.Editor, UserStatus.Active, Anchor.AddDays(-3)),
            Make("Priya Natarajan", UserRole.Viewer, UserStatus.Invited, null),
            Make("Tomas Herrera", UserRole.Editor, UserStatus.Active, Anchor.AddDays(-1)),
            Make("Grace Kim", UserRole.Admin, UserStatus.Active, Anchor.AddDays(-4)),
            Make("Louis Moreau", UserRole.Viewer, UserStatus.Suspended, new DateTime(2026, 5, 28, 9, 20, 0)),
            Make("Sofia Ricci", UserRole.Editor, UserStatus.Deactivated, new DateTime(2026, 6, 30, 16, 45, 0)),
        ];

    private static User Make(string name, UserRole role, UserStatus status, DateTime? lastActive) =>
        new()
        {
            Name = name,
            Email = EmailFor(name),
            Role = role,
            Status = status,
            LastActiveUtc = lastActive,
        };

    /// <summary>"first.last@northwind.dev", lowercased (spec §4).</summary>
    public static string EmailFor(string name)
    {
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string first = parts.Length > 0 ? parts[0] : name;
        string last = parts.Length > 1 ? parts[^1] : "";
        string local = last.Length == 0 ? first : $"{first}.{last}";
        return local.ToLowerInvariant() + "@" + Domain;
    }

    // ── Generated 34 (spec §4: ~4 Admin / 14 Editor / 16 Viewer; ~26 Active / 3 Invited / 3 Suspended / 2 Deactivated) ──

    private static readonly string[] FirstNames =
    [
        "Elena",
        "Marco",
        "Yuki",
        "Omar",
        "Freya",
        "Diego",
        "Nadia",
        "Kenji",
        "Isla",
        "Raj",
        "Clara",
        "Hugo",
        "Leila",
        "Anton",
        "Mira",
        "Pablo",
        "Ingrid",
        "Sami",
        "Rosa",
        "Bjorn",
        "Aiko",
        "Felix",
        "Noor",
        "Ravi",
        "Sven",
    ];

    private static readonly string[] LastNames =
    [
        "Novak",
        "Costa",
        "Sato",
        "Haddad",
        "Larsen",
        "Rossi",
        "Petrov",
        "Yamada",
        "Murphy",
        "Singh",
        "Fischer",
        "Dubois",
        "Khan",
        "Bauer",
        "Silva",
        "Nguyen",
        "Berg",
        "Farah",
        "Vidal",
        "Holm",
        "Tanaka",
        "Weiss",
        "Aziz",
        "Mehta",
        "Lindqvist",
    ];

    // Fixed role/status ladders — exact counts, deterministic pairing with generated names.
    private static readonly UserRole[] GeneratedRoles = BuildLadder(
        (UserRole.Admin, 4),
        (UserRole.Editor, 14),
        (UserRole.Viewer, 16)
    );

    private static readonly UserStatus[] GeneratedStatuses = BuildLadder(
        (UserStatus.Active, 26),
        (UserStatus.Invited, 3),
        (UserStatus.Suspended, 3),
        (UserStatus.Deactivated, 2)
    );

    private static IEnumerable<User> GeneratedUsers()
    {
        var rng = new Random(42);
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in MockupUsers())
            taken.Add(m.Name);

        var users = new List<User>(34);
        for (int i = 0; i < 34; i++)
        {
            string name = NextUniqueName(rng, taken);
            var role = GeneratedRoles[i];
            var status = GeneratedStatuses[i];
            // Invited users never signed in (spec: null LastActive ⟺ Invited). Everyone else gets
            // a date spread across the 90 days before the anchor.
            DateTime? lastActive = status == UserStatus.Invited ? null : Anchor.AddMinutes(-rng.Next(30, 90 * 24 * 60));
            users.Add(
                new User
                {
                    Name = name,
                    Email = EmailFor(name),
                    Role = role,
                    Status = status,
                    LastActiveUtc = lastActive,
                }
            );
        }
        return users;
    }

    private static string NextUniqueName(Random rng, HashSet<string> taken)
    {
        for (int guard = 0; guard < 1000; guard++)
        {
            string name = $"{FirstNames[rng.Next(FirstNames.Length)]} {LastNames[rng.Next(LastNames.Length)]}";
            if (taken.Add(name))
                return name;
        }
        throw new InvalidOperationException("Ran out of unique name combinations.");
    }

    private static T[] BuildLadder<T>(params (T Value, int Count)[] segments)
    {
        var list = new List<T>();
        foreach (var (value, count) in segments)
            for (int i = 0; i < count; i++)
                list.Add(value);
        return [.. list];
    }

    // ── Relative-time label (spec §4: "2 minutes ago", "Yesterday", "May 28" — byte-for-byte) ──

    /// <summary>
    /// The "when last active" label relative to <see cref="Anchor"/>. Sub-day ages read as
    /// minutes/hours, one day as "Yesterday", up to five days as "N days ago", and older dates
    /// as an absolute "MMM d" (so "Jun 30" — six days — is a date, matching the mockup). Null
    /// (invited) renders the em dash.
    /// </summary>
    public static string RelativeLabel(DateTime? lastActive)
    {
        if (lastActive is not { } when)
            return "—"; // em dash

        var delta = Anchor - when;
        if (delta < TimeSpan.Zero)
            delta = TimeSpan.Zero;
        int days = (Anchor.Date - when.Date).Days;

        if (days <= 0)
        {
            if (delta.TotalMinutes < 1)
                return "Just now";
            if (delta.TotalMinutes < 60)
            {
                int minutes = (int)delta.TotalMinutes;
                return minutes == 1 ? "1 minute ago" : $"{minutes} minutes ago";
            }
            int hours = (int)delta.TotalHours;
            return hours == 1 ? "1 hour ago" : $"{hours} hours ago";
        }
        if (days == 1)
            return "Yesterday";
        if (days <= 5)
            return $"{days} days ago";
        return when.ToString("MMM d", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// The date-range trigger label (spec §2/§5), e.g. "Apr 6 – Jul 6, 2026". When both endpoints
    /// fall in the same year the year prints once, after the end date.
    /// </summary>
    public static string RangeLabel(DateTime start, DateTime end)
    {
        var inv = CultureInfo.InvariantCulture;
        return start.Year == end.Year
            ? $"{start.ToString("MMM d", inv)} – {end.ToString("MMM d, yyyy", inv)}"
            : $"{start.ToString("MMM d, yyyy", inv)} – {end.ToString("MMM d, yyyy", inv)}";
    }

    /// <summary>
    /// The semantic dot color for a status (spec §4 mapping: Active→Success, Invited→Info,
    /// Suspended→Warning, Deactivated→ForegroundSubtle). Resolved from live tokens so it tracks
    /// the theme.
    /// </summary>
    public static Darkraise.Win32UI.Graphics.Color StatusDotColor(
        Darkraise.Win32UI.Theming.ThemeTokens tokens,
        UserStatus status
    ) =>
        status switch
        {
            UserStatus.Active => tokens.Success.Base,
            UserStatus.Invited => tokens.Info.Base,
            UserStatus.Suspended => tokens.Warning.Base,
            _ => tokens.ForegroundSubtle,
        };

    /// <summary>Display label for a status (title-cased enum name).</summary>
    public static string StatusLabel(UserStatus status) => status.ToString();

    /// <summary>Display label for a role.</summary>
    public static string RoleLabel(UserRole role) => role.ToString();

    /// <summary>Roles a user can hold, in menu order.</summary>
    public static IReadOnlyList<UserRole> Roles { get; } = [UserRole.Admin, UserRole.Editor, UserRole.Viewer];

    /// <summary>Status filter options, "All statuses" first (spec §3).</summary>
    public static IReadOnlyList<string> StatusFilterOptions { get; } =
    ["All statuses", "Active", "Invited", "Suspended", "Deactivated"];

    /// <summary>Rows-per-page options (spec §2/§8 GAP-3).</summary>
    public static IReadOnlyList<int> PageSizes { get; } = [8, 16, 32];
}
