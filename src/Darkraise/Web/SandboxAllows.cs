using Darkraise.Web.Networking;

namespace Darkraise.Web;

/// <summary>What a page may do that the <c>sandbox</c> attribute of a frame, or its server, can take from it.</summary>
[Flags]
internal enum SandboxAllows
{
    None = 0,
    Scripts = 1,

    /// <summary>The page has its own origin and not an opaque one.</summary>
    SameOrigin = 2,
    Forms = 4,
    Popups = 8,

    /// <summary>What it opens in another window is not in the sandbox.</summary>
    FreePopups = 16,

    /// <summary>It leads the page around it elsewhere.</summary>
    Top = 32,
    TopByUser = 64,
    Programs = 128,
    Modals = 256,
    Downloads = 512,
    All = 1023,
}

internal static class Sandbox
{
    /// <summary>Reads what a server allows its page by the <c>sandbox</c> directives of its policies.</summary>
    public static SandboxAllows Of(IReadOnlyList<NetworkHeader> headers) =>
        ContentPolicies
            .Of(headers, "sandbox")
            .Aggregate(SandboxAllows.All, (allows, tokens) => allows & Of(string.Join(' ', tokens)));

    /// <summary>Reads a <c>sandbox</c> attribute (HTML §7.1.5).</summary>
    /// <param name="attribute">Its value; null when the frame has none, which allows everything.</param>
    /// <returns>What its page may do.</returns>
    public static SandboxAllows Of(string? attribute)
    {
        if (attribute is null)
            return SandboxAllows.All;
        SandboxAllows allows = SandboxAllows.None;
        foreach (string token in attribute.ToLowerInvariant().Split([' ', '\t', '\n', '\f', '\r']))
            allows |= token switch
            {
                "allow-scripts" => SandboxAllows.Scripts,
                "allow-same-origin" => SandboxAllows.SameOrigin,
                "allow-forms" => SandboxAllows.Forms,
                "allow-popups" => SandboxAllows.Popups | SandboxAllows.Programs,
                "allow-popups-to-escape-sandbox" => SandboxAllows.FreePopups,
                "allow-top-navigation" => SandboxAllows.Top | SandboxAllows.TopByUser | SandboxAllows.Programs,
                "allow-top-navigation-by-user-activation" => SandboxAllows.TopByUser,
                "allow-top-navigation-to-custom-protocols" => SandboxAllows.Programs,
                "allow-modals" => SandboxAllows.Modals,
                "allow-downloads" => SandboxAllows.Downloads,
                _ => SandboxAllows.None,
            };
        return allows;
    }
}
