namespace Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource.Compile;

/// <summary>Inputs to a compile that the source document does not carry.</summary>
public sealed class ScriptCompileOptions
{
    /// <summary>File version to emit. Only 7 and 8 are supported, and they share one tail layout;
    /// 6 and below carry extra fields on Star, StarLink, Ship and Group that no source document can
    /// supply.</summary>
    public uint Version { get; init; } = 8;

    /// <summary>Replaces <see cref="ScriptSourceDocument.ScriptName"/> as the text-table path prefix
    /// and therefore as the identity every emitted <c>CT("Script.&lt;name&gt;.N")</c> reference
    /// names. Renaming a script without it silently orphans every translated string.</summary>
    public string? ScriptNameOverride { get; init; }

    /// <summary>Text-table ids new text must not take, because another script's rows already hold them in the
    /// shared Lang.dat table. Text the document's own table already holds keeps its id.</summary>
    public IReadOnlySet<int>? ReservedTextIds { get; init; }
}
