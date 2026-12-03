using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Metadata;

/// <summary>When the database generates a column's value.</summary>
[Experimental("DRDATA001")]
internal enum ValueGeneration
{
    /// <summary>Never: the application always supplies the value.</summary>
    Never,

    /// <summary>When the row is inserted.</summary>
    OnAdd,

    /// <summary>When the row is inserted or updated.</summary>
    OnAddOrUpdate,
}
