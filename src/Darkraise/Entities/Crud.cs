namespace Darkraise.Entities;

/// <summary>
/// Represents CRUD operation flags.
/// </summary>
[Flags]
public enum Crud
{
    None = 0,
    Create = 1,
    Read = 2,
    Update = 4,
    Delete = 8,
    All = Create | Read | Update | Delete,
}
