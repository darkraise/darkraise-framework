using Darkraise.Imaging;
using Darkraise.Inference.Architectures;
using Darkraise.Inference.Cpu;
using Darkraise.Inference.Running;
using Darkraise.Inference.Tokenization;

namespace Darkraise.Inference;

/// <summary>A model that makes vectors of texts, with its tokenizer and what stands before a query and a document.</summary>
internal sealed class EmbeddingRunner : IDisposable
{
    private readonly LoadedEncoder _encoder;
    private readonly int _threads;

    private EmbeddingRunner(LoadedEncoder encoder, int threads, string? queryPrompt, string? documentPrompt)
    {
        _encoder = encoder;
        _threads = threads;
        QueryPrompt = queryPrompt;
        DocumentPrompt = documentPrompt;
        if (Tokenizer.Before.Count + Tokenizer.After.Count == 0)
            throw new UnsupportedFormatException(
                "The tokenizer of the model puts no token around a text, which is not supported for vectors."
            );
    }

    internal LocalModelInfo Info => _encoder.Info;

    /// <summary>What the model runs on, which a loss can change.</summary>
    internal ComputeDevice Device => _encoder.Device;

    internal TextTokenizer Tokenizer => _encoder.Tokenizer;

    /// <summary>The length of a whole vector.</summary>
    internal int Dimensions => _encoder.Head.Vectors!.Dense is [.., var last] ? last.Outputs : _encoder.Spec.Width;

    /// <summary>The most tokens of a text with those that frame it.</summary>
    internal int MostTokens => _encoder.Spec.Positions;

    /// <summary>What stands before a query; null when nobody knows it.</summary>
    internal string? QueryPrompt { get; }

    /// <summary>What stands before a document; null when nobody knows it.</summary>
    internal string? DocumentPrompt { get; }

    /// <summary>Opens a model and loads it.</summary>
    /// <exception cref="FileFormatException">A file is damaged, over a limit, or of a kind that is not supported.</exception>
    /// <exception cref="IOException">A file is missing.</exception>
    /// <exception cref="ComputeDeviceException">The device is missing, or its memory is too small.</exception>
    internal static EmbeddingRunner Load(string path, EmbeddingModelOptions options, CancellationToken cancellationToken)
    {
        string? query = options.QueryPrompt,
            document = options.DocumentPrompt;
        int threads = CpuBackend.ThreadsOf(options.Threads);
        LoadedEncoder encoder = LoadedEncoder.Load(
            path,
            HeadKind.Vectors,
            options,
            stored =>
            {
                query ??= stored.VectorSettings?.QueryPrompt;
                document ??= stored.VectorSettings?.DocumentPrompt;
            },
            cancellationToken
        );
        try
        {
            return new EmbeddingRunner(encoder, threads, query, document);
        }
        catch
        {
            encoder.Dispose();
            throw;
        }
    }

    /// <summary>The tokens of each text, with those that frame it. What looks like a special token in a text stays text.</summary>
    /// <param name="prompt">What stands before each text and is one text with it.</param>
    /// <param name="texts">The texts.</param>
    /// <param name="cancellationToken">Ends the work.</param>
    internal int[][] Encode(string prompt, IReadOnlyList<string> texts, CancellationToken cancellationToken)
    {
        int[][] tokens = new int[texts.Count][];
        ParallelOptions options = new() { CancellationToken = cancellationToken, MaxDegreeOfParallelism = _threads };
        Parallel.For(0, tokens.Length, options, i =>
            tokens[i] = [
                .. Tokenizer.Encode(prompt + texts[i], [], isFramed: true, cancellationToken).Select(token => token.Token),
            ]
        );
        return tokens;
    }

    /// <summary>The vector of each text.</summary>
    /// <param name="texts">Their tokens, no more than <see cref="MostTokens"/> each.</param>
    /// <param name="dimensions">How many of its first numbers a vector keeps before it gets the length 1.</param>
    /// <param name="cancellationToken">Drops all texts.</param>
    /// <exception cref="NotFiniteNumberException">The model computed something that is no number.</exception>
    /// <exception cref="ComputeDeviceException">The device was lost or has too little memory.</exception>
    internal Task<ReadOnlyMemory<float>[]> RunAsync(int[][] texts, int dimensions, CancellationToken cancellationToken)
    {
        TextPooling pooling = _encoder.Head.Vectors!.Pooling;
        return _encoder.RunAsync(
            texts.Select(tokens => new EncoderRequest(
                tokens,
                pooling switch
                {
                    TextPooling.Mean => [.. Enumerable.Range(0, tokens.Length)],
                    TextPooling.First => [0],
                    _ => [tokens.Length - 1],
                }
            )),
            result => Shorten(result.Vector, dimensions),
            cancellationToken
        );
    }

    /// <summary>Waits for the running step. Texts that are not done end with an <see cref="ObjectDisposedException"/>.</summary>
    public void Dispose() => _encoder.Dispose();

    private static ReadOnlyMemory<float> Shorten(float[] vector, int dimensions)
    {
        float[] kept = vector[..dimensions];
        double squares = 0;
        foreach (float number in kept)
            squares += (double)number * number;
        // There is no direction in a vector of zeros.
        if (squares > 0)
        {
            double length = Math.Sqrt(squares);
            for (int i = 0; i < kept.Length; i++)
                kept[i] = (float)(kept[i] / length);
        }

        return kept;
    }
}
