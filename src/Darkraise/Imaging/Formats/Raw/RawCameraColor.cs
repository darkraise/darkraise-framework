namespace Darkraise.Imaging.Formats.Raw;

/// <summary>
/// The colour facts a raw file carries about the camera that made it, in LibRaw's convention, whichever
/// <see cref="IRawDecoder"/> supplies them. These are measurements from the file, not choices a decoder makes:
/// <see cref="CamMul"/> is the white balance the photographer's camera recorded at capture, and
/// <see cref="RgbCam"/> is the matrix that takes that camera's native sensor primaries to sRGB.
/// </summary>
/// <param name="CamMul">
/// As-shot per-channel multipliers, four entries in LibRaw's order: R, G1, B, G2. The second green is
/// separate because most Bayer sensors carry two green sites per cell; <see cref="RawDecoder"/>, which reads
/// sensors of three colours, leaves it 0. All four are 0 for a file that states none.
/// <para>The scale is the file's own: a DNG's gains are the reciprocals of its neutral, near 1, while a Canon states about
/// 1024 for green, a Pentax 8192 and a Kodak 65536. Divide by the green entry before multiplying pixels.</para>
/// </param>
/// <param name="PreMul">
/// The camera's daylight (D65) neutral gains, four entries in LibRaw's order. Distinct from
/// <see cref="CamMul"/>: that is the balance this particular photograph was shot at, this is the
/// body's own calibration. LibRaw normalises <see cref="RgbCam"/> by these values, so recovering the
/// DNG ColorMatrix means dividing them back out.
/// <para>⚠ BEFORE DIVIDING BY THESE, read both of the following. They are measured from the corpus
/// Sony ILCE-6400, which reports (2.6526406, 0.93576473, 1.4023277, 0).</para>
/// <para>These gains are UNNORMALISED, as LibRaw reports them and as <see cref="RawDecoder"/> computes them from the
/// file's matrix: the reciprocals of the camera's response to white. Green is NOT unity: it is 0.936 on that body.
/// Divide the array through by its green entry to get the ratios the matrix arithmetic actually wants. All are 1 for a
/// camera without a matrix, and for one whose matrix is from colours that it has balanced itself, such as Kodak's DC120.
/// Where a matrix is known only from balanced samples, as with some of Phase One's and Leaf's backs, they are the as-shot
/// gains.</para>
/// <para>The fourth entry, the second green, is ZERO on a three-colour sensor -- it is absent, not
/// merely small, so dividing by it faults. Substitute the first green for it, as dcraw does.</para>
/// </param>
/// <param name="RgbCam">
/// The 3x4 camera-to-sRGB matrix, row-major, twelve entries. Four columns rather than three for the
/// same reason: the fourth is the second green's contribution, and it is zero on three-colour sensors.
/// <see cref="RawDecoder"/> inverts the file's own matrix for it, and gives the unit matrix for a file without one.
/// </param>
/// <remarks>
/// ⚠ The three numeric members are arrays, so the equality a record struct generates is REFERENCE equality over
/// them: two instances read from the same file, one after the other, compare unequal. Nothing compares
/// these today -- the develop plan cache keys on <c>Parameters</c> alone -- but this type reaches
/// <c>RawFileSource</c> and so <c>DevelopState</c>, and anything that starts comparing those inherits
/// the surprise. Value semantics would mean writing <c>Equals</c> and <c>GetHashCode</c> by hand.
/// </remarks>
/// <param name="Make">
/// The camera make. A DNG's is as the file names it. For the makers' own formats <see cref="RawDecoder"/> gives one short
/// name whatever the file adds to it, so that "NIKON CORPORATION" is Nikon and "EASTMAN KODAK COMPANY" Kodak: Canon, Epson,
/// Fujifilm, Hasselblad, Kodak, Leaf, Leica, Minolta, Nikon, Olympus, Panasonic, Pentax, Phase One, Ricoh, Samsung, Sigma or
/// Sony; OM Digital Solutions, whose files hold Olympus's form, keeps its own.
/// </param>
/// <param name="Model">The camera model; in the makers' own formats without the make in front of it.</param>
public readonly record struct RawCameraColor(float[] CamMul, float[] PreMul, float[] RgbCam, string Make, string Model);
