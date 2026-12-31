namespace Darkraise.Browser.Model;

/// <summary>What a tab is doing. It is in one state at a time.</summary>
public enum TabState
{
    /// <summary>It has no page: the start page shows.</summary>
    Empty,

    /// <summary>It goes to an address; what showed before stays until the new page is ready.</summary>
    Loading,

    /// <summary>It shows a page.</summary>
    Loaded,

    /// <summary>The address gave no page.</summary>
    Failed,

    /// <summary>The site's certificate is not trusted; nothing leads past that.</summary>
    CertificateError,

    /// <summary>The computer has no connection; the tab loads again when there is one.</summary>
    Offline,
}

/// <summary>What stands in the page area.</summary>
public enum TabArea
{
    /// <summary>The start page.</summary>
    StartPage,

    /// <summary>The web page.</summary>
    Page,

    /// <summary><see cref="BrowserTab.Error"/>, drawn by the browser's own controls.</summary>
    Error,
}

/// <summary>What the address bar says of the way to the page.</summary>
public enum SecurityMark
{
    /// <summary>Nothing: no page, one on its way, a failed one, or a text that is being typed.</summary>
    None,

    /// <summary>A lock: the page came over https.</summary>
    Secure,

    /// <summary>"Not secure": it came over http.</summary>
    NotSecure,

    /// <summary>"File": it is a file of this computer.</summary>
    File,

    /// <summary>"Not secure" in the error colour: the certificate is not trusted.</summary>
    NotTrusted,
}

/// <summary>The icon of a tab.</summary>
public enum TabIcon
{
    /// <summary>That of a new tab.</summary>
    StartPage,

    /// <summary>A globe: a page without an icon of its own.</summary>
    Globe,

    /// <summary>A sheet of paper: a file of this computer.</summary>
    File,

    /// <summary>A warning: there is no page.</summary>
    Warning,

    /// <summary>The page's own, <see cref="BrowserTab.SiteIcon"/>.</summary>
    Site,
}
