using Darkraise.Imaging;
using Darkraise.Inference.Files;

namespace Darkraise.Inference.Tokenization;

/// <summary>What a piece of a SentencePiece model is for.</summary>
internal enum SentencePieceType
{
    Normal = 1,

    /// <summary>Stands for what no piece covers.</summary>
    Unknown = 2,

    /// <summary>A sign such as the end of a text, which no text has.</summary>
    Control = 3,

    /// <summary>Kept whole wherever a text has it.</summary>
    UserDefined = 4,

    /// <summary>Not used for a text.</summary>
    Unused = 5,
    Byte = 6,
}

/// <summary>How a SentencePiece model cuts a text.</summary>
internal enum SentencePieceModelType
{
    Unigram = 1,
    Bpe = 2,
    Word = 3,
    Char = 4,
}

/// <summary>A piece of text with its score, a log-probability. A space is written as <c>▁</c>.</summary>
internal readonly record struct SentencePiece(string Text, float Score, SentencePieceType Type);

/// <summary>The content of a <c>.spm</c> or <c>.model</c> file of SentencePiece.</summary>
internal sealed class SentencePieceModel
{
    /// <summary>What a model writes for a space.</summary>
    internal const char Space = '▁';

    // The limit of SentencePiece itself.
    private const int MaxPieceBytes = 8000;

    private readonly List<SentencePiece> _pieces = [];

    private SentencePieceModel() { }

    /// <summary>The pieces; the place in the list is the number that the model knows a piece by.</summary>
    internal IReadOnlyList<SentencePiece> Pieces => _pieces;

    /// <summary>The number of the one piece of the type <see cref="SentencePieceType.Unknown"/>.</summary>
    internal int UnknownPiece { get; private set; } = -1;

    internal SentencePieceModelType Type { get; private set; } = SentencePieceModelType.Unigram;

    /// <summary>The rules for single characters; null when the model has none.</summary>
    internal CharacterMap? CharacterMap { get; private set; }

    /// <summary>Whether a text is read as if a space stood before it.</summary>
    internal bool AddsLeadingSpace { get; private set; } = true;

    /// <summary>Whether spaces at the ends are dropped and several in a row are read as one.</summary>
    internal bool RemovesExtraSpaces { get; private set; } = true;

    /// <summary>Reads a file.</summary>
    /// <exception cref="FileFormatException">The file is damaged, over a limit, or needs what is not supported.</exception>
    internal static SentencePieceModel Read(
        ReadOnlySpan<byte> file,
        InferenceLimits limits,
        CancellationToken cancellationToken = default
    )
    {
        SentencePieceModel model = new();
        ProtobufReader reader = new(file);
        while (reader.ReadField())
        {
            switch (reader.Field)
            {
                case 1:
                    if (model._pieces.Count % 4096 == 0)
                        cancellationToken.ThrowIfCancellationRequested();
                    if (model._pieces.Count == limits.MaxVocabulary)
                        throw new InferenceLimitExceededException(
                            $"The SentencePiece model has more than {limits.MaxVocabulary} pieces."
                        );
                    model.ReadPiece(reader.ReadBytes());
                    break;
                case 2:
                    model.ReadTrainer(reader.ReadBytes());
                    break;
                case 3:
                    model.ReadNormalizer(reader.ReadBytes());
                    break;
                case 5:
                    RefuseDenormalizer(reader.ReadBytes());
                    break;
            }
        }

        if (model.UnknownPiece < 0)
            throw new MalformedFileException("The SentencePiece model is damaged: it has no piece for what is unknown.");
        return model;
    }

    private void ReadPiece(ReadOnlySpan<byte> message)
    {
        string text = "";
        float score = 0;
        int type = (int)SentencePieceType.Normal;
        ProtobufReader reader = new(message);
        while (reader.ReadField())
        {
            switch (reader.Field)
            {
                case 1:
                    text = reader.ReadString();
                    break;
                case 2:
                    score = reader.ReadSingle();
                    break;
                case 3:
                    type = reader.ReadInt32();
                    break;
            }
        }

        int number = _pieces.Count;
        if (text.Length == 0 || message.Length > MaxPieceBytes)
            throw new MalformedFileException($"The SentencePiece model is damaged: piece {number} is empty or too long.");
        if (!float.IsFinite(score))
            throw new MalformedFileException($"The SentencePiece model is damaged: the score of piece {number} is {score}.");
        switch ((SentencePieceType)type)
        {
            case SentencePieceType.Unknown when UnknownPiece >= 0:
                throw new MalformedFileException("The SentencePiece model is damaged: it has two pieces for what is unknown.");
            case SentencePieceType.Unknown:
                UnknownPiece = number;
                break;
            case SentencePieceType.Byte:
                throw Unsupported("byte_fallback");
            case SentencePieceType.Normal
            or SentencePieceType.Control
            or SentencePieceType.UserDefined
            or SentencePieceType.Unused:
                break;
            default:
                throw new MalformedFileException($"The SentencePiece model is damaged: piece {number} has the type {type}.");
        }

        _pieces.Add(new SentencePiece(text, score, (SentencePieceType)type));
    }

    private void ReadTrainer(ReadOnlySpan<byte> message)
    {
        ProtobufReader reader = new(message);
        while (reader.ReadField())
        {
            switch (reader.Field)
            {
                case 3:
                    int type = reader.ReadInt32();
                    if (type is < (int)SentencePieceModelType.Unigram or > (int)SentencePieceModelType.Char)
                        throw new MalformedFileException($"The SentencePiece model is damaged: its type is {type}.");
                    Type = (SentencePieceModelType)type;
                    break;
                case 24 when reader.ReadBoolean():
                    throw Unsupported("treat_whitespace_as_suffix");
                case 35 when reader.ReadBoolean():
                    throw Unsupported("byte_fallback");
            }
        }
    }

    private void ReadNormalizer(ReadOnlySpan<byte> message)
    {
        ProtobufReader reader = new(message);
        while (reader.ReadField())
        {
            switch (reader.Field)
            {
                case 2:
                    ReadOnlySpan<byte> map = reader.ReadBytes();
                    CharacterMap = map.IsEmpty ? null : CharacterMap.Read(map);
                    break;
                case 3:
                    AddsLeadingSpace = reader.ReadBoolean();
                    break;
                case 4:
                    RemovesExtraSpaces = reader.ReadBoolean();
                    break;
                case 5 when !reader.ReadBoolean():
                    throw Unsupported("escape_whitespaces = false");
            }
        }
    }

    private static void RefuseDenormalizer(ReadOnlySpan<byte> message)
    {
        ProtobufReader reader = new(message);
        while (reader.ReadField())
        {
            if (reader.Field == 2 && !reader.ReadBytes().IsEmpty)
                throw Unsupported("denormalizer_spec");
        }
    }

    private static UnsupportedFormatException Unsupported(string feature) =>
        new($"The SentencePiece model uses {feature}, which is not supported.");
}
