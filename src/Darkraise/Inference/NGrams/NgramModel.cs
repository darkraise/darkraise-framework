using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Inference.NGrams;

/// <summary>What a model counts: the words of a sentence or its characters.</summary>
public enum NgramUnit
{
    /// <summary>What stands between white space.</summary>
    Word,

    /// <summary>A code point. White space of every kind is the same character, U+2581 in a file.</summary>
    Character,
}

/// <summary>How likely a sentence is.</summary>
/// <param name="Log10Probability">The logarithm to the base 10, the sentence's end included.</param>
/// <param name="Units">The words or characters of the sentence, without its end.</param>
/// <param name="UnknownUnits">Those of them that the model does not have.</param>
public readonly record struct NgramScore(double Log10Probability, int Units, int UnknownUnits);

/// <summary>How likely one word or character of a sentence is after those before it.</summary>
/// <param name="Start">Where it begins in the sentence.</param>
/// <param name="Length">Its length in the sentence.</param>
/// <param name="Log10Probability">The logarithm to the base 10.</param>
/// <param name="MatchedOrder">The length of the longest sequence of the model that ends here: 1 when nothing before it helped.</param>
public readonly record struct NgramUnitScore(int Start, int Length, float Log10Probability, int MatchedOrder);

/// <summary>A classic language model that counts words or characters. Thread-safe.</summary>
public sealed class NgramModel : IDisposable
{
    private readonly NgramStore _store;

    internal NgramModel(NgramStore store, NgramUnit unit)
    {
        _store = store;
        Unit = unit;
    }

    /// <summary>The longest sequence that the model knows.</summary>
    public int Order => _store.Order;

    /// <summary>
    /// What the model counts. A file does not say it, so a loaded model counts characters when each of its words is one
    /// character.
    /// </summary>
    public NgramUnit Unit { get; }

    /// <summary>
    /// Reads an ARPA file or a KenLM probing binary. A binary is used in place: it must not be made shorter while the model is in
    /// use.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <param name="limits">The sizes that the file may declare; null takes <see cref="InferenceLimits.Default"/>.</param>
    /// <param name="cancellationToken">Ends the reading.</param>
    /// <exception cref="FileFormatException">The file is damaged, of another kind or over a limit.</exception>
    public static NgramModel Load(string path, InferenceLimits? limits = null, CancellationToken cancellationToken = default)
    {
        MappedFile file = MappedFile.Open(path);
        try
        {
            return Load(file, isMapped: true, limits ?? InferenceLimits.Default, cancellationToken);
        }
        catch
        {
            file.Dispose();
            throw;
        }
    }

    /// <summary>Reads a file that is in memory. A binary is copied.</summary>
    internal static NgramModel Load(ReadOnlyMemory<byte> file, InferenceLimits limits, CancellationToken cancellationToken) =>
        Load(MappedFile.FromMemory(file), isMapped: false, limits, cancellationToken);

    /// <summary>How likely a sentence is. The texts <c>&lt;s&gt;</c>, <c>&lt;/s&gt;</c> and <c>&lt;unk&gt;</c> in it are unknown words.</summary>
    /// <param name="sentence">The sentence, without marks for its start and end.</param>
    /// <param name="cancellationToken">Ends the search: in a damaged binary each word can take long.</param>
    /// <exception cref="MalformedFileException">
    /// The model is a damaged binary, in which a word of the sentence has a probability that is no finite number.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The model was disposed.</exception>
    public NgramScore Score(string sentence, CancellationToken cancellationToken = default) =>
        Score(sentence, null, cancellationToken);

    /// <summary>The probability of each unit with its place, to find damaged text. The sentence's end is not among them.</summary>
    /// <param name="sentence">The sentence, without marks for its start and end.</param>
    /// <param name="cancellationToken">Ends the search: in a damaged binary each word can take long.</param>
    /// <exception cref="MalformedFileException">
    /// The model is a damaged binary, in which a word of the sentence has a probability that is no finite number.
    /// </exception>
    /// <exception cref="ObjectDisposedException">The model was disposed.</exception>
    public IReadOnlyList<NgramUnitScore> ScoreUnits(string sentence, CancellationToken cancellationToken = default)
    {
        List<NgramUnitScore> units = [];
        Score(sentence, units, cancellationToken);
        return units;
    }

    /// <summary>Writes a KenLM probing binary. A file of this name is replaced once the new one is whole.</summary>
    /// <param name="path">The file.</param>
    /// <exception cref="ObjectDisposedException">The model was disposed.</exception>
    public void Save(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        _store.Enter();
        try
        {
            FileReplacement.Write(path, _store.WriteTo);
        }
        finally
        {
            _store.Exit();
        }
    }

    /// <summary>Frees the memory once no other thread uses the model.</summary>
    public void Dispose() => _store.Dispose();

    private static unsafe NgramModel Load(
        MappedFile file,
        bool isMapped,
        InferenceLimits limits,
        CancellationToken cancellationToken
    )
    {
        if (file.Length > limits.MaxFileBytes)
            throw new InferenceLimitExceededException(
                $"The file has {file.Length} bytes, and {limits.MaxFileBytes} are allowed."
            );
        int name = KenLmFormat.Name.Length;
        NgramStore store;
        if (file.Length < name || !file.Slice(0, name).SequenceEqual(KenLmFormat.Name))
        {
            store = ArpaReader.Read(file, limits, cancellationToken);
            file.Dispose();
        }
        else if (isMapped)
        {
            byte* start = (byte*)Unsafe.AsPointer(ref MemoryMarshal.GetReference(file.Slice(0, 1)));
            store = KenLmReader.Read(start, file.Length, file, limits, cancellationToken);
        }
        else
        {
            NgramMemory copy = new(file.Length);
            try
            {
                file.Slice(0, (int)file.Length).CopyTo(new Span<byte>(copy.Start, (int)file.Length));
                store = KenLmReader.Read(copy.Start, file.Length, copy, limits, cancellationToken);
            }
            catch
            {
                copy.Dispose();
                throw;
            }
        }

        return new NgramModel(store, NgramWords.UnitOf(store.Words));
    }

    private NgramScore Score(string sentence, List<NgramUnitScore>? places, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sentence);
        _store.Enter();
        try
        {
            NgramScorer scorer = new(_store, stackalloc uint[KenLmFormat.MaxOrder], stackalloc float[2 * KenLmFormat.MaxOrder]);
            NgramWords words = new(sentence, Unit);
            double sum = 0;
            int units = 0,
                unknown = 0;
            while (words.Read())
            {
                cancellationToken.ThrowIfCancellationRequested();
                ulong hash = words.Hash();
                uint word = NgramWords.IsSpecial(hash) ? 0 : _store.FindWord(hash);
                float probability = Check(scorer.Next(word, out int matched));
                sum += probability;
                units++;
                if (word == 0)
                    unknown++;
                places?.Add(new NgramUnitScore(words.Start, words.Length, probability, matched));
            }

            sum += Check(scorer.Next(_store.FindWord(NgramWords.EndHash), out _));
            return new NgramScore(sum, units, unknown);
        }
        finally
        {
            _store.Exit();
        }

        // A binary is used in place, so its numbers are not read before they are needed.
        static float Check(float probability) =>
            float.IsFinite(probability)
                ? probability
                : throw new MalformedFileException("The KenLM file is damaged: a probability in it is no finite number.");
    }
}
