using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Darkraise.Imaging.Metadata.Iptc;

// A Photoshop image resource block (spec §3): resources of a signature, an id, a Pascal name padded to an even length,
// a size and data padded to an even length. Every resource is kept as its stored bytes; only a replaced one is
// written anew, under its old signature and name.
internal sealed class IrbBlock
{
    private readonly List<Resource> _resources;

    private IrbBlock(List<Resource> resources)
    {
        _resources = resources;
    }

    public IReadOnlyList<(ushort Id, ReadOnlyMemory<byte> Data)> Resources => _resources.Select(r => (r.Id, r.Data)).ToList();

    public static IrbBlock Parse(ReadOnlySpan<byte> bytes)
    {
        var resources = new List<Resource>();
        Walk(bytes, resources);
        return new IrbBlock(resources);
    }

    // The resources read whole before the first malformed one, so a block that does not parse still gives up an
    // intact 0x0404 resource that precedes the defect, as the JPEG codec's own walk does.
    public static IrbBlock ParseBeforeDefect(ReadOnlySpan<byte> bytes)
    {
        var resources = new List<Resource>();
        try
        {
            Walk(bytes, resources);
        }
        catch (MalformedFileException)
        {
            // The resources before the defect are already in the list.
        }

        return new IrbBlock(resources);
    }

    private static void Walk(ReadOnlySpan<byte> bytes, List<Resource> resources)
    {
        int pos = 0;
        while (pos < bytes.Length)
        {
            if (!bytes[pos..].ContainsAnyExcept((byte)0))
            {
                break;
            }

            int start = pos;
            if (bytes.Length - pos < 7 || !IsSignature(bytes.Slice(pos, 4)))
            {
                throw new MalformedFileException($"The Photoshop resource at {start} has no 8BIM signature.");
            }

            ushort id = BinaryPrimitives.ReadUInt16BigEndian(bytes[(pos + 4)..]);
            int nameLength = 1 + bytes[pos + 6];
            nameLength += nameLength & 1;
            pos += 6 + nameLength;
            if (bytes.Length - pos < 4)
            {
                throw new MalformedFileException($"The Photoshop resource 0x{id:X4} at {start} ends inside its header.");
            }

            uint size = BinaryPrimitives.ReadUInt32BigEndian(bytes[pos..]);
            pos += 4;
            if (size > (uint)(bytes.Length - pos))
            {
                throw new MalformedFileException(
                    $"The Photoshop resource 0x{id:X4} at {start} declares {size} bytes, past the end of the {bytes.Length}-byte block."
                );
            }

            int dataStart = pos - start;
            pos += (int)size;
            if ((size & 1) != 0 && pos < bytes.Length)
            {
                pos++;
            }

            resources.Add(new Resource(id, bytes[start..pos].ToArray(), dataStart, (int)size));
        }
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Security",
        "CA5351:Do Not Use Broken Cryptographic Algorithms",
        Justification = "Resource 0x0425 is defined as the MD5 of the IPTC block; it is a change check, not security."
    )]
    public static byte[] Digest(ReadOnlySpan<byte> iim) => MD5.HashData(iim);

    public ReadOnlyMemory<byte>? Get(ushort id)
    {
        foreach (var resource in _resources)
        {
            if (resource.Id == id)
            {
                return resource.Data;
            }
        }

        return null;
    }

    // A new block with the first resource of the id holding the bytes (its signature and name kept), or the
    // resource appended under 8BIM with an empty name.
    public IrbBlock With(ushort id, byte[] bytes)
    {
        ArgumentNullException.ThrowIfNull(bytes);
        var resources = new List<Resource>(_resources);
        int index = resources.FindIndex(r => r.Id == id);
        ReadOnlySpan<byte> prefix = index >= 0 ? resources[index].Raw.Span[..(resources[index].DataStart - 4)] : [];
        var raw = new byte[(index >= 0 ? prefix.Length : 8) + 4 + bytes.Length + (bytes.Length & 1)];
        if (index >= 0)
        {
            prefix.CopyTo(raw);
        }
        else
        {
            "8BIM"u8.CopyTo(raw);
            BinaryPrimitives.WriteUInt16BigEndian(raw.AsSpan(4), id);
        }

        int dataStart = (index >= 0 ? prefix.Length : 8) + 4;
        BinaryPrimitives.WriteUInt32BigEndian(raw.AsSpan(dataStart - 4), (uint)bytes.Length);
        bytes.CopyTo(raw, dataStart);
        var resource = new Resource(id, raw, dataStart, bytes.Length);
        if (index >= 0)
        {
            resources[index] = resource;
        }
        else
        {
            resources.Add(resource);
        }

        return new IrbBlock(resources);
    }

    public IrbBlock Without(ushort id) => new([.. _resources.Where(r => r.Id != id)]);

    // A stored last resource may end on its odd data without the pad byte; it gets one only when a resource now
    // follows it, so an unchanged block writes back byte for byte.
    public byte[] ToBytes()
    {
        long length = 0;
        for (int i = 0; i < _resources.Count; i++)
        {
            length += Padded(i);
        }

        var bytes = new byte[length];
        int at = 0;
        for (int i = 0; i < _resources.Count; i++)
        {
            _resources[i].Raw.Span.CopyTo(bytes.AsSpan(at));
            at += Padded(i);
        }

        return bytes;
    }

    private int Padded(int index)
    {
        int length = _resources[index].Raw.Length;
        return length + (length & 1 & (index < _resources.Count - 1 ? 1 : 0));
    }

    private static bool IsSignature(ReadOnlySpan<byte> signature) =>
        signature.SequenceEqual("8BIM"u8)
        || signature.SequenceEqual("MeSa"u8)
        || signature.SequenceEqual("PHUT"u8)
        || signature.SequenceEqual("AgHg"u8)
        || signature.SequenceEqual("DCSR"u8);

    private sealed record Resource(ushort Id, ReadOnlyMemory<byte> Raw, int DataStart, int DataLength)
    {
        public ReadOnlyMemory<byte> Data => Raw.Slice(DataStart, DataLength);
    }
}
