namespace Darkraise.Documents.Office;

/// <summary>What an Office file says about itself.</summary>
public sealed record OfficeProperties
{
    /// <summary>The title.</summary>
    public string? Title { get; init; }

    /// <summary>The subject.</summary>
    public string? Subject { get; init; }

    /// <summary>Who wrote it.</summary>
    public string? Creator { get; init; }

    /// <summary>Words to find it by, in one text.</summary>
    public string? Keywords { get; init; }

    /// <summary>The comments on it.</summary>
    public string? Description { get; init; }

    /// <summary>The category.</summary>
    public string? Category { get; init; }

    /// <summary>The state, for example "Draft".</summary>
    public string? Status { get; init; }

    /// <summary>The language, as a tag such as <c>en-GB</c>.</summary>
    public string? Language { get; init; }

    /// <summary>Who saved it last.</summary>
    public string? LastModifiedBy { get; init; }

    /// <summary>How often it was saved.</summary>
    public string? Revision { get; init; }

    /// <summary>The version its writer gave it.</summary>
    public string? Version { get; init; }

    /// <summary>When it was made.</summary>
    public DateTimeOffset? Created { get; init; }

    /// <summary>When it was saved last.</summary>
    public DateTimeOffset? Modified { get; init; }

    /// <summary>When it was printed last.</summary>
    public DateTimeOffset? LastPrinted { get; init; }

    /// <summary>The program that wrote it.</summary>
    public string? Application { get; init; }

    /// <summary>The company of its writer.</summary>
    public string? Company { get; init; }

    /// <summary>The manager of its writer.</summary>
    public string? Manager { get; init; }

    /// <summary>
    /// The properties its writer added. They are read as <see cref="string"/>, <see cref="long"/>, <see cref="double"/>,
    /// <see cref="bool"/> or <see cref="DateTimeOffset"/>.
    /// </summary>
    public IReadOnlyDictionary<string, object> Custom { get; init; } = new Dictionary<string, object>();
}
