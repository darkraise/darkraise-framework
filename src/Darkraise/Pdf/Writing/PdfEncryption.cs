namespace Darkraise.Pdf.Writing;

/// <summary>How a new file is encrypted: with 256 bits of AES, which programs since 2010 open.</summary>
public sealed record PdfEncryption
{
    /// <summary>The password that opens the file; empty unless set, so that anyone opens it, with the permissions given.</summary>
    public string UserPassword { get; init; } = "";

    /// <summary>The password that opens the file with every permission; null for one that nobody knows.</summary>
    public string? OwnerPassword { get; init; }

    /// <summary>What someone may do who opens the file with the user's password: everything unless set.</summary>
    public PdfPermissions Permissions { get; init; } = PdfPermissions.All;
}
