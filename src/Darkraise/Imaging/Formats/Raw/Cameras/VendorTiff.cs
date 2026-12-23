using Darkraise.Imaging.Primitives;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Formats.Raw.Cameras;

/// <summary>The TIFF structure of a maker's file: its directories, the camera's name, the picture and the previews.</summary>
internal sealed class VendorTiff
{
    /// <summary>The headers of a TIFF, an ORF (IIRO, IIRS, MMOR) and an RW2 or RWL (IIU).</summary>
    public static TiffHeaderRules Rules { get; } = new(true, true, false, true, [0x4F52, 0x5352, 0x0055]);

    private VendorTiff() { }

    /// <summary>
    /// Reads the first chain of directories, their SubIFDs and the Exif directory; at most 64 in all, each once. A damaged
    /// directory other than the first is left out.
    /// </summary>
    /// <param name="source">The file.</param>
    /// <param name="offset">Where the structure starts; offsets inside it count from here.</param>
    /// <param name="context">The decode.</param>
    /// <exception cref="MalformedFileException">The header or the first directory is damaged.</exception>
    public static VendorTiff Open(IByteSource source, long offset, RawDecodeContext context) =>
        throw new NotImplementedException();

    /// <summary>Reads the values of the directories' entries.</summary>
    public TiffReader Reader => throw new NotImplementedException();

    /// <summary>Every directory, in the order of the file: a SubIFD follows its parent.</summary>
    public IReadOnlyList<TiffIfd> Directories => throw new NotImplementedException();

    /// <summary>
    /// The maker's name, shortened to one of <see cref="CameraTable"/>'s spellings (Canon, Epson, Fujifilm, Hasselblad, Kodak,
    /// Leaf, Leica, Minolta, Nikon, Olympus, Panasonic, Pentax, Phase One, Ricoh, Samsung, Sigma, Sony; OM Digital Solutions
    /// is Olympus); a maker not among them as the file has it. Empty when the file states none.
    /// </summary>
    public string Make => throw new NotImplementedException();

    /// <summary>The model without the maker's name in front, blanks at either end taken off.</summary>
    public string Model => throw new NotImplementedException();

    /// <summary>The EXIF orientation, 1-8; 1 when the file states none or another number.</summary>
    public int Orientation => throw new NotImplementedException();

    /// <summary>
    /// The directory of the sensor's picture, by dcraw's rule: the largest one that is not a JPEG preview; of equal ones the
    /// one with more bits a sample. Null when there is none.
    /// </summary>
    public TiffIfd? Picture => throw new NotImplementedException();

    /// <summary>The integer values of an entry, or empty when the directory has none or it holds more than the limit allows.</summary>
    public ulong[] Values(TiffIfd directory, ushort tag) => throw new NotImplementedException();

    /// <summary>The maker note, or null when there is none or its form is not one <see cref="MakerNote.Open"/> knows.</summary>
    public MakerNote? OpenMakerNote() => throw new NotImplementedException();

    /// <summary>
    /// The JPEG previews of the directories (JPEGInterchangeFormat, or one strip of compression 6, 7 or 34892 that is not
    /// lossless). A maker's other previews are the reader's to add.
    /// </summary>
    public IReadOnlyList<RawPreview> Previews() => throw new NotImplementedException();

    /// <summary>
    /// Names a maker and a model as <see cref="Make"/> and <see cref="Model"/> do, for a file that is no TIFF.
    /// </summary>
    public static (string Make, string Model) Name(string make, string model) => throw new NotImplementedException();
}
