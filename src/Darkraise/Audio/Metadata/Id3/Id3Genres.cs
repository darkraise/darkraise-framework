using System.Globalization;

namespace Darkraise.Audio.Metadata.Id3;

/// <summary>The genres that ID3 and MP4 files name by numbers: the 80 of ID3v1 and those that Winamp added.</summary>
internal static class Id3Genres
{
    private static readonly string[] s_names =
    [
        .. (
            "Blues|Classic Rock|Country|Dance|Disco|Funk|Grunge|Hip-Hop|Jazz|Metal|New Age|Oldies|Other|Pop|R&B|Rap|Reggae|Rock"
            + "|Techno|Industrial|Alternative|Ska|Death Metal|Pranks|Soundtrack|Euro-Techno|Ambient|Trip-Hop|Vocal|Jazz+Funk"
            + "|Fusion|Trance|Classical|Instrumental|Acid|House|Game|Sound Clip|Gospel|Noise|AlternRock|Bass|Soul|Punk|Space"
            + "|Meditative|Instrumental Pop|Instrumental Rock|Ethnic|Gothic|Darkwave|Techno-Industrial|Electronic|Pop-Folk"
            + "|Eurodance|Dream|Southern Rock|Comedy|Cult|Gangsta|Top 40|Christian Rap|Pop/Funk|Jungle|Native American|Cabaret"
            + "|New Wave|Psychadelic|Rave|Showtunes|Trailer|Lo-Fi|Tribal|Acid Punk|Acid Jazz|Polka|Retro|Musical|Rock & Roll"
            + "|Hard Rock|Folk|Folk-Rock|National Folk|Swing|Fast Fusion|Bebob|Latin|Revival|Celtic|Bluegrass|Avantgarde"
            + "|Gothic Rock|Progressive Rock|Psychedelic Rock|Symphonic Rock|Slow Rock|Big Band|Chorus|Easy Listening|Acoustic"
            + "|Humour|Speech|Chanson|Opera|Chamber Music|Sonata|Symphony|Booty Bass|Primus|Porn Groove|Satire|Slow Jam|Club"
            + "|Tango|Samba|Folklore|Ballad|Power Ballad|Rhythmic Soul|Freestyle|Duet|Punk Rock|Drum Solo|A Cappella|Euro-House"
            + "|Dance Hall|Goa|Drum & Bass|Club-House|Hardcore Techno|Terror|Indie|BritPop|Negerpunk|Polsk Punk|Beat"
            + "|Christian Gangsta Rap|Heavy Metal|Black Metal|Crossover|Contemporary Christian|Christian Rock|Merengue|Salsa"
            + "|Thrash Metal|Anime|Jpop|Synthpop|Abstract|Art Rock|Baroque|Bhangra|Big Beat|Breakbeat|Chillout|Downtempo|Dub|EBM"
            + "|Eclectic|Electro|Electroclash|Emo|Experimental|Garage|Global|IDM|Illbient|Industro-Goth|Jam Band|Krautrock"
            + "|Leftfield|Lounge|Math Rock|New Romantic|Nu-Breakz|Post-Punk|Post-Rock|Psytrance|Shoegaze|Space Rock|Trop Rock"
            + "|World Music|Neoclassical|Audiobook|Audio Theatre|Neue Deutsche Welle|Podcast|Indie Rock|G-Funk|Dubstep"
            + "|Garage Rock|Psybient"
        ).Split('|'),
    ];

    internal static int Count => s_names.Length;

    internal static string? NameOf(int number) => number >= 0 && number < s_names.Length ? s_names[number] : null;

    /// <summary>The number of a name; 255 when it has none.</summary>
    internal static byte NumberOf(string? name)
    {
        int at = Array.FindIndex(s_names, one => one.Equals(name, StringComparison.OrdinalIgnoreCase));
        return at < 0 ? (byte)255 : (byte)at;
    }

    /// <summary>Reads the texts of a frame, whose genres may be names, numbers, or numbers in brackets before a name.</summary>
    internal static List<string> Read(TagSource source, IEnumerable<string> texts)
    {
        var genres = new List<string>();
        foreach (string text in texts)
        {
            ReadOnlySpan<char> left = text.AsSpan().Trim();
            while (left.StartsWith('(') && !left.StartsWith("(("))
            {
                int end = left.IndexOf(')');
                if (end < 0 || Known(left[1..end]) is not { } name)
                    break;
                source.CountItem();
                left = left[(end + 1)..].TrimStart();
                // The name behind a number often repeats it.
                if (!left.Equals(name, StringComparison.OrdinalIgnoreCase))
                    genres.Add(name);
            }

            if (left.StartsWith("(("))
                left = left[1..];
            if (left.Length > 0)
                genres.Add(Known(left) ?? left.ToString());
        }

        return genres;
    }

    private static string? Known(ReadOnlySpan<char> text) =>
        text switch
        {
            "RX" => "Remix",
            "CR" => "Cover",
            _ => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? NameOf(number) : null,
        };
}
