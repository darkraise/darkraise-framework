using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging;

namespace Darkraise.Audio.Metadata.Id3;

/// <summary>The tags of an MP3 file: ID3v2 at its start and ID3v1 at its end.</summary>
internal sealed class Id3Tags
{
    private const int OldLength = 128;
    private const int ApeEndLength = 32;

    // The frames that have a property of their own.
    private static readonly HashSet<string> s_known =
    [
        "TIT2",
        "TALB",
        "TPE1",
        "TPE2",
        "TCOM",
        "TCON",
        "TRCK",
        "TPOS",
        "TDRC",
        "TCOP",
        "TPUB",
    ];

    private readonly TagSource _source;
    private readonly List<Id3Frame> _frames;
    private readonly long _soundStart;
    private readonly long _soundEnd;
    private readonly byte[] _old = new byte[OldLength];

    /// <summary>Reads the tags.</summary>
    /// <param name="source">The file.</param>
    /// <param name="tagLength">How long the tag at its start is, which is the one that is read and written; 0 without one.</param>
    /// <param name="tagsEnd">Where all tags end that stand there in a row.</param>
    internal Id3Tags(TagSource source, long tagLength, long tagsEnd)
    {
        _source = source;
        _soundStart = Math.Min(tagLength, source.Length);
        _frames = tagLength > 0 ? Id3Reader.Read(source, 0, tagLength) : [];
        _soundEnd = source.Length;
        if (source.Length - _soundStart >= OldLength && source.Peek(source.Length - OldLength, _old).StartsWith("TAG"u8))
            _soundEnd -= OldLength;
        long end = _soundEnd - ApeLength();
        // A damaged tag may tell of more than it has.
        TimeSpan? duration =
            MpegFrames.Measure(source, tagsEnd, end)
            ?? (tagsEnd > _soundStart ? MpegFrames.Measure(source, _soundStart, end) : null);
        if (duration is null)
            throw new UnsupportedFormatException("The file has no MPEG sound of layers I to III.");
        AudioTags tags = Read();
        Info = new(AudioFormat.Mp3, duration, HasOld ? Join(tags, ReadOld()) : tags);
    }

    internal AudioTagInfo Info { get; }

    private bool HasOld => _soundEnd < _source.Length;

    // How long a tag of another kind is that stands behind the sound.
    private long ApeLength()
    {
        ReadOnlySpan<byte> end = _source.Peek(_soundEnd - ApeEndLength, stackalloc byte[ApeEndLength]);
        if (end.Length < ApeEndLength || !end.StartsWith("APETAGEX"u8))
            return 0;
        bool hasStart = (end[23] & 0x80) != 0;
        long length = BinaryPrimitives.ReadUInt32LittleEndian(end[12..]) + (hasStart ? ApeEndLength : 0L);
        return length <= _soundEnd - _soundStart ? length : 0;
    }

    private AudioTags Read()
    {
        (int? track, int? trackCount) = TagFields.ReadPair(First("TRCK"));
        (int? disc, int? discCount) = TagFields.ReadPair(First("TPOS"));
        var pictures = new List<AudioPicture>();
        var others = new List<(string, string)>();
        foreach (Id3Frame frame in _frames)
        {
            if (frame.Id == "APIC")
            {
                if (ReadPicture(frame.Data) is { } picture)
                    pictures.Add(picture);
            }
            else if (frame.Id == "TXXX")
            {
                if (NameOf(frame) is { Length: > 0 } name)
                    others.AddRange(Texts(frame).Skip(1).Select(text => (name, text)));
            }
            else if (frame.Id[0] == 'T' && !s_known.Contains(frame.Id))
                others.AddRange(Texts(frame).Select(text => (frame.Id, text)));
        }

        return new()
        {
            Title = First("TIT2"),
            Album = First("TALB"),
            Artists = All("TPE1"),
            AlbumArtists = All("TPE2"),
            Composers = All("TCOM"),
            Genres = [.. Id3Genres.Read(_source, All("TCON"))],
            TrackNumber = track,
            TrackCount = trackCount,
            DiscNumber = disc,
            DiscCount = discCount,
            Date = First("TDRC"),
            Comment = WordsOf(FindWords("COMM")),
            Lyrics = WordsOf(FindWords("USLT")),
            Copyright = First("TCOP"),
            Publisher = First("TPUB"),
            Pictures = pictures,
            Chapters = Id3Chapters.Read(_frames),
            Other = TagFields.Others(others),
        };
    }

    private List<string> Texts(Id3Frame frame) => Id3Text.ReadAll(_source, frame.Data[0], frame.Data.AsSpan(1));

    private static string NameOf(Id3Frame frame) => Id3Text.ReadFirst(frame.Data[0], frame.Data.AsSpan(1));

    private string[] All(string id) =>
        [.. _frames.Where(frame => frame.Id == id).SelectMany(Texts).Where(text => text.Length > 0)];

    private string? First(string id) => All(id).FirstOrDefault();

    // Comments and lyrics have a language and a name. That without a name counts, or the first that no program made for itself.
    private int FindWords(string id)
    {
        int found = -1;
        for (int i = 0; i < _frames.Count; i++)
        {
            if (_frames[i].Id != id || _frames[i].Data.Length < 5)
                continue;
            ReadOnlySpan<byte> data = _frames[i].Data.AsSpan(4);
            string name = Id3Text.Read(_frames[i].Data[0], ref data);
            if (name.Length == 0)
                return i;
            if (found < 0 && !name.StartsWith("iTun", StringComparison.Ordinal))
                found = i;
        }

        return found;
    }

    private string? WordsOf(int frame)
    {
        if (frame < 0)
            return null;
        byte[] bytes = _frames[frame].Data;
        ReadOnlySpan<byte> data = bytes.AsSpan(4);
        _ = Id3Text.Read(bytes[0], ref data);
        return Id3Text.Read(bytes[0], ref data);
    }

    private static AudioPicture? ReadPicture(byte[] data)
    {
        ReadOnlySpan<byte> left = data.AsSpan(1);
        string mediaType = Id3Text.Read(0, ref left);
        // An arrow says that only an address follows.
        if (left.Length < 2 || mediaType == "-->")
            return null;
        byte kind = left[0];
        left = left[1..];
        string description = Id3Text.Read(data[0], ref left);
        ReadOnlyMemory<byte> picture = data.AsMemory(data.Length - left.Length);
        if (!mediaType.Contains('/', StringComparison.Ordinal))
            mediaType = AudioPicture.FindMediaType(picture.Span) ?? $"image/{mediaType.ToLowerInvariant()}";
        return new(
            kind <= (byte)AudioPictureKind.PublisherLogo ? (AudioPictureKind)kind : AudioPictureKind.Other,
            mediaType,
            picture
        )
        {
            Description = description,
        };
    }

    // The old tag tells what the new one leaves out; its texts end after 30 letters.
    private static AudioTags Join(AudioTags tags, AudioTags old) =>
        tags with
        {
            Title = tags.Title ?? old.Title,
            Album = tags.Album ?? old.Album,
            Artists = tags.Artists.Count > 0 ? tags.Artists : old.Artists,
            Genres = tags.Genres.Count > 0 ? tags.Genres : old.Genres,
            TrackNumber = tags.TrackNumber ?? old.TrackNumber,
            Date = tags.Date ?? old.Date,
            Comment = tags.Comment ?? old.Comment,
        };

    private AudioTags ReadOld()
    {
        // The later form ends the comment with a 0 and the number of the track.
        bool hasTrack = _old[125] == 0 && _old[126] != 0;
        string? artist = Old(33, 30);
        return new()
        {
            Title = Old(3, 30),
            Artists = artist is null ? [] : [artist],
            Album = Old(63, 30),
            Date = Old(93, 4),
            Comment = Old(97, hasTrack ? 28 : 30),
            TrackNumber = hasTrack ? _old[126] : null,
            Genres = Id3Genres.NameOf(_old[127]) is { } genre ? [genre] : [],
        };

        string? Old(int start, int length)
        {
            ReadOnlySpan<byte> text = _old.AsSpan(start, length);
            int end = text.IndexOf((byte)0);
            return Encoding.Latin1.GetString(end < 0 ? text : text[..end]).TrimEnd() is { Length: > 0 } found ? found : null;
        }
    }

    internal void Write(TagChanges changes, Stream destination)
    {
        // What only the old tag says goes into the new one too.
        if (_frames.Count == 0)
            changes = new(new AudioTags(), changes.After);
        AudioTags tags = changes.After;
        SetText(changes.Title, "TIT2", tags.Title);
        SetText(changes.Album, "TALB", tags.Album);
        SetTexts(changes.Artists, "TPE1", tags.Artists);
        SetTexts(changes.AlbumArtists, "TPE2", tags.AlbumArtists);
        SetTexts(changes.Composers, "TCOM", tags.Composers);
        // The genres of older versions are numbers in brackets, which 2.4 has no more.
        SetTexts(changes.Genres || _frames.Exists(frame => frame.Id == "TCON"), "TCON", tags.Genres);
        SetText(changes.Track, "TRCK", TagFields.WritePair(tags.TrackNumber, tags.TrackCount));
        SetText(changes.Disc, "TPOS", TagFields.WritePair(tags.DiscNumber, tags.DiscCount));
        SetText(changes.Date, "TDRC", tags.Date);
        SetWords(changes.Comment, "COMM", tags.Comment);
        SetWords(changes.Lyrics, "USLT", tags.Lyrics);
        SetText(changes.Copyright, "TCOP", tags.Copyright);
        SetText(changes.Publisher, "TPUB", tags.Publisher);
        if (changes.Pictures)
            Replace(frame => frame.Id == "APIC" && ReadPicture(frame.Data) is not null, tags.Pictures.Select(WritePicture));
        HashSet<string> ids = [.. _frames.Select(frame => frame.Id)];
        TagFields.Replace(
            _frames,
            frame =>
                frame.Id == "TXXX" ? NameOf(frame)
                : frame.Id[0] == 'T' && !s_known.Contains(frame.Id) ? frame.Id
                : null,
            [.. changes.Other.Select(name => (name, MakeOther(name, changes.ValuesOf(name), ids)))]
        );
        if (changes.Chapters)
            Replace(frame => frame.Id is "CHAP" or "CTOC", Id3Chapters.Write(tags.Chapters, Info.Duration, _frames));
        else
            ForgetPlaces();

        long start = _soundStart;
        // Some files have several tags in a row. Without the first, the next would count.
        while (_frames.Count == 0 && Id3Reader.LengthAt(_source, start) is > 0 and var length && length < _soundEnd - start)
        {
            _source.CountItem();
            start += length;
        }

        destination.Write(Id3Writer.Write(_frames, _soundStart));
        _source.Copy(start, _soundEnd - start, destination);
        if (HasOld)
            destination.Write(WriteOld(tags));
    }

    // Where the sound of a chapter begins in the file is not kept: the tag may have another length.
    private void ForgetPlaces()
    {
        foreach (Id3Frame frame in _frames)
        {
            if (frame.Id == "CHAP" && Id3Chapters.HeadLength("CHAP", frame.Data) is { } head)
                frame.Data.AsSpan(head - 8, 8).Fill(0xFF);
        }
    }

    private void Replace(Predicate<Id3Frame> isOld, IEnumerable<Id3Frame> frames)
    {
        int at = _frames.FindIndex(isOld);
        _frames.RemoveAll(isOld);
        _frames.InsertRange(at < 0 ? _frames.Count : at, frames);
    }

    private void SetText(bool isChanged, string id, string? text) => SetTexts(isChanged, id, text is null ? [] : [text]);

    private void SetTexts(bool isChanged, string id, IReadOnlyList<string> texts)
    {
        if (isChanged)
            Replace(frame => frame.Id == id, texts.Count == 0 ? [] : [new(id, Id3Text.Write(texts))]);
    }

    private void SetWords(bool isChanged, string id, string? words)
    {
        if (!isChanged)
            return;
        int at = FindWords(id);
        // XXX: the language is not known.
        byte[] head = [.. "XXX\0"u8];
        if (at >= 0)
        {
            byte[] old = _frames[at].Data;
            string name = Id3Text.ReadFirst(old[0], old.AsSpan(4));
            head = [.. old.AsSpan(1, 3), .. Encoding.UTF8.GetBytes(name), 0];
            _frames.RemoveAt(at);
        }

        if (words is not null)
            _frames.Insert(at < 0 ? _frames.Count : at, new(id, [3, .. head, .. Encoding.UTF8.GetBytes(words)]));
    }

    private static Id3Frame[] MakeOther(string name, IReadOnlyList<string> texts, HashSet<string> ids)
    {
        if (texts.Count == 0)
            return [];
        string id = name.ToUpperInvariant();
        if (s_known.Contains(id) || id == "TXXX")
            throw new ArgumentException($"'{name}' has a property of its own.", nameof(name));
        // A frame of the file or of the standard; all other names are those of texts that a user adds.
        bool isFrame = id is ['T', _, _, _] && (ids.Contains(id) || Id3Reader.IsText(id));
        return [isFrame ? new(id, Id3Text.Write(texts)) : new("TXXX", Id3Text.Write(texts.Prepend(name)))];
    }

    private static Id3Frame WritePicture(AudioPicture picture) =>
        new(
            "APIC",
            [
                3,
                .. Encoding.Latin1.GetBytes(picture.MediaType),
                0,
                (byte)picture.Kind,
                .. Encoding.UTF8.GetBytes(picture.Description),
                0,
                .. picture.Data.Span,
            ]
        );

    private static byte[] WriteOld(AudioTags tags)
    {
        var old = new byte[OldLength];
        "TAG"u8.CopyTo(old);
        Put(tags.Title, 3, 30);
        Put(tags.Artists.Count == 0 ? null : string.Join(", ", tags.Artists), 33, 30);
        Put(tags.Album, 63, 30);
        Put(tags.Year is null ? null : tags.Date, 93, 4);
        bool hasTrack = tags.TrackNumber is > 0 and < 256;
        Put(tags.Comment, 97, hasTrack ? 28 : 30);
        if (hasTrack)
            old[126] = (byte)tags.TrackNumber!.Value;
        old[127] = Id3Genres.NumberOf(tags.Genres.Count == 0 ? null : tags.Genres[0]);
        return old;

        void Put(string? text, int start, int length)
        {
            ReadOnlySpan<byte> bytes = Encoding.Latin1.GetBytes(text ?? "");
            bytes[..Math.Min(bytes.Length, length)].CopyTo(old.AsSpan(start));
        }
    }
}
