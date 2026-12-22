using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers.Sqlite.Pager;

// The database header's fields a write transaction sets, each named by its offset (fileformat2 §1.3). The page count,
// change counter and freelist fields belong to the pager and the freelist.
[Experimental("DRDATA001")]
internal enum HeaderField
{
    SchemaCookie = 40,
    SchemaFormat = 44,
    DefaultCacheSize = 48,
    TextEncoding = 56,
    UserVersion = 60,
    ApplicationId = 68,
}
