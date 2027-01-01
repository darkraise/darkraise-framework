using System.Runtime.CompilerServices;

namespace Darkraise.Text.Unicode;

/// <summary>A character with whatever its text keeps about it, such as its place.</summary>
internal interface INormalizable<TSelf>
    where TSelf : struct, INormalizable<TSelf>
{
    int CodePoint { get; }

    /// <summary>A part of what this character decomposes to.</summary>
    TSelf Part(int codePoint);

    /// <summary>The character that this one and a mark behind it make together.</summary>
    TSelf Join(TSelf mark, int composed);
}

/// <summary>Told of the work of a normalization, so that its caller can hold it to a time and a size.</summary>
internal interface INormalizationWatch
{
    /// <summary>Called in every loop with its index.</summary>
    void Pace(int index);

    /// <summary>Called before a list grows by so many bytes.</summary>
    void Allocate(long bytes);
}

/// <summary>
/// The canonical normalization forms of UAX #15: NFD is <see cref="Decompose"/> of every character and then
/// <see cref="Order"/>, and NFC is that and then <see cref="Compose"/>. Unlike <see cref="string.Normalize()"/> they do not
/// depend on the globalization mode of the process.
/// </summary>
internal static class Normalization
{
    /// <summary>Below this nothing decomposes, so a text of such characters is in NFD.</summary>
    internal const int FirstDecomposed = 0xC0;

    /// <summary>Below this nothing is a mark or composes with what is before it, so a text of such characters is in NFC.</summary>
    internal const int FirstMark = 0x300;

    internal static int CombiningClass(int codePoint) =>
        codePoint < FirstMark ? 0 : UnicodeProperties.GetCombiningClass(codePoint);

    /// <summary>Adds what a character decomposes to, or the character itself.</summary>
    internal static void Decompose<T, TWatch>(T character, List<T> output, TWatch watch)
        where T : struct, INormalizable<T>
        where TWatch : struct, INormalizationWatch
    {
        int codePoint = character.CodePoint;
        if (codePoint < FirstDecomposed || !UnicodeProperties.TryDecompose(codePoint, out int first, out int second))
        {
            if (output.Count == output.Capacity)
                watch.Allocate(2L * Unsafe.SizeOf<T>() * output.Capacity);
            output.Add(character);
            return;
        }
        Decompose(character.Part(first), output, watch);
        if (second != 0)
            Decompose(character.Part(second), output, watch);
    }

    /// <summary>Puts every run of marks of a decomposed text into the canonical order.</summary>
    internal static void Order<T, TWatch>(List<T> characters, TWatch watch)
        where T : struct, INormalizable<T>
        where TWatch : struct, INormalizationWatch
    {
        for (int start = 0; start < characters.Count; )
        {
            watch.Pace(start);
            start = CombiningClass(characters[start].CodePoint) == 0 ? start + 1 : OrderMarks(characters, start, watch);
        }
    }

    /// <summary>Orders the run of marks at a place by combining class, stably. Returns the run's end.</summary>
    internal static int OrderMarks<T, TWatch>(List<T> characters, int start, TWatch watch)
        where T : struct, INormalizable<T>
        where TWatch : struct, INormalizationWatch
    {
        // The classes are below 256, so counting sorts a run of any length in one pass.
        const int Classes = 256;
        const int LongRun = 32;
        int end = start + 1;
        bool ordered = true;
        for (; end < characters.Count && CombiningClass(characters[end].CodePoint) is > 0 and int cc; end++)
        {
            watch.Pace(end);
            ordered &= CombiningClass(characters[end - 1].CodePoint) <= cc;
        }
        if (ordered)
            return end;
        if (end - start <= LongRun)
        {
            for (int i = start + 1; i < end; i++)
            {
                T mark = characters[i];
                int j = i - 1;
                for (; j >= start && CombiningClass(characters[j].CodePoint) > CombiningClass(mark.CodePoint); j--)
                    characters[j + 1] = characters[j];
                characters[j + 1] = mark;
            }
            return end;
        }
        const int HeaderBytes = 24;
        watch.Allocate((2 * HeaderBytes) + (sizeof(int) * Classes) + ((long)Unsafe.SizeOf<T>() * (end - start)));
        T[] run = [.. characters.GetRange(start, end - start)];
        var places = new int[Classes];
        for (int i = 0; i < run.Length; i++)
        {
            watch.Pace(i);
            places[CombiningClass(run[i].CodePoint)]++;
        }
        int place = start;
        for (int i = 0; i < places.Length; i++)
            (places[i], place) = (place, place + places[i]);
        for (int i = 0; i < run.Length; i++)
        {
            watch.Pace(i);
            characters[places[CombiningClass(run[i].CodePoint)]++] = run[i];
        }
        return end;
    }

    /// <summary>Joins the characters of a decomposed and ordered text wherever a composed one stands for them.</summary>
    internal static void Compose<T, TWatch>(List<T> characters, TWatch watch)
        where T : struct, INormalizable<T>
        where TWatch : struct, INormalizationWatch
    {
        int starter = -1;
        int lastClass = -1;
        int write = 0;
        for (int read = 0; read < characters.Count; read++)
        {
            watch.Pace(read);
            T character = characters[read];
            int codePoint = character.CodePoint;
            int cc = CombiningClass(codePoint);
            bool blocked = codePoint < FirstMark || (lastClass != -1 && (lastClass == 0 || lastClass >= cc));
            if (
                starter >= 0
                && !blocked
                && UnicodeProperties.TryCompose(characters[starter].CodePoint, codePoint, out int composed)
            )
            {
                characters[starter] = characters[starter].Join(character, composed);
                continue;
            }
            if (cc == 0)
            {
                starter = write;
                lastClass = -1;
            }
            else
                lastClass = cc;
            characters[write++] = character;
        }
        characters.RemoveRange(write, characters.Count - write);
    }
}
