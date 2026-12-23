using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Remote.Testing;

// The ATTRS of a request. Null is what it does not name.
[Experimental("DRREMOTE001")]
internal readonly record struct SftpPeerChanges(
    ulong? Size,
    (uint User, uint Group)? Owner,
    uint? Permissions,
    (uint Access, uint Write)? Times
)
{
    public static SftpPeerChanges Read(ref WireReader reader)
    {
        uint flags = reader.ReadUInt32();
        ulong? size = null;
        (uint User, uint Group)? owner = null;
        uint? permissions = null;
        (uint Access, uint Write)? times = null;
        if ((flags & 1) != 0)
        {
            size = reader.ReadUInt64();
        }

        if ((flags & 2) != 0)
        {
            owner = (reader.ReadUInt32(), reader.ReadUInt32());
        }

        if ((flags & 4) != 0)
        {
            permissions = reader.ReadUInt32();
        }

        if ((flags & 8) != 0)
        {
            times = (reader.ReadUInt32(), reader.ReadUInt32());
        }

        if ((flags & 0x8000_0000) != 0)
        {
            for (uint pairs = reader.ReadUInt32(); pairs > 0; pairs--)
            {
                _ = reader.ReadString();
                _ = reader.ReadString();
            }
        }

        return new SftpPeerChanges(size, owner, permissions, times);
    }
}
