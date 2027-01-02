using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;

namespace Darkraise.Inference.Vulkan.Shaders;

/// <summary>The compiled shaders, from the file that <c>tools/inference/shaders.py</c> writes and describes.</summary>
internal sealed class ShaderModules
{
    private ShaderModules(Dictionary<string, byte[]> sources, Dictionary<string, uint[]> words)
    {
        Sources = sources;
        Words = words;
    }

    /// <summary>The SHA-256 of each source at the time when it was compiled, by the name of its file.</summary>
    internal IReadOnlyDictionary<string, byte[]> Sources { get; }

    /// <summary>The SPIR-V of each module.</summary>
    internal IReadOnlyDictionary<string, uint[]> Words { get; }

    /// <exception cref="InvalidDataException">The file was not written by the script, or is damaged.</exception>
    /// <exception cref="EndOfStreamException">The file ends too early.</exception>
    internal static ShaderModules Read(Stream file)
    {
        using GZipStream content = new(file, CompressionMode.Decompress);
        using BinaryReader reader = new(content, Encoding.ASCII);
        Span<byte> magic = stackalloc byte[4];
        reader.ReadExactly(magic);
        if (!magic.SequenceEqual("DRSH"u8))
            throw new InvalidDataException("This is no file with compiled shaders.");

        Dictionary<string, byte[]> sources = [];
        for (uint left = reader.ReadUInt32(); left > 0; left--)
        {
            byte[] hash = new byte[32];
            string name = reader.ReadString();
            reader.ReadExactly(hash);
            sources.Add(name, hash);
        }

        Dictionary<string, uint[]> modules = [];
        for (uint left = reader.ReadUInt32(); left > 0; left--)
        {
            string name = reader.ReadString();
            int count = reader.ReadInt32();
            if (count is < 5 or > 1 << 22)
                throw new InvalidDataException($"The shader '{name}' has {count} words.");
            uint[] words = new uint[count];
            reader.ReadExactly(MemoryMarshal.AsBytes(words.AsSpan()));
            modules.Add(name, words);
        }

        return new ShaderModules(sources, modules);
    }
}
