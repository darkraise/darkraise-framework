namespace Darkraise.Imaging.Metadata;

/// <summary>The shape of an <see cref="XmpProperty"/> value.</summary>
public enum XmpPropertyKind
{
    /// <summary>A text value, or a URI when <see cref="XmpProperty.IsUri"/> is set.</summary>
    Simple,

    /// <summary>A structure of named fields.</summary>
    Struct,

    /// <summary>An unordered array (<c>rdf:Bag</c>).</summary>
    Bag,

    /// <summary>An ordered array (<c>rdf:Seq</c>).</summary>
    Seq,

    /// <summary>An array of alternatives (<c>rdf:Alt</c>), such as language alternatives.</summary>
    Alt,
}
