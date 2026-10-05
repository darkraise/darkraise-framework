using System.Collections.Immutable;
using System.Text;
using Darkraise.Imaging.Formats.Hardening;
using Darkraise.Imaging;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats.Dcp;

/// <summary>
/// Parses an Adobe camera profile (`.dcp`), which is a TIFF container carrying a single IFD of DNG
/// colour tags. Every length and offset is read through <see cref="SafeBinaryReader"/> so a hostile
/// profile cannot walk off the buffer (NFR-10).
/// </summary>
public static class DcpReader
{
    // A .dcp's TIFF magic is "CR" read little-endian, not the 42 an ordinary TIFF carries. A reader
    // validating 42 rejects every camera profile ever written.
    private const ushort DcpMagic = 0x4352;

    private const ushort TagUniqueCameraModel = 0xC614;
    private const ushort TagColorMatrix1 = 0xC621;
    private const ushort TagColorMatrix2 = 0xC622;
    private const ushort TagCalibrationIlluminant1 = 0xC65A;
    private const ushort TagCalibrationIlluminant2 = 0xC65B;
    private const ushort TagProfileName = 0xC6F8;
    private const ushort TagProfileToneCurve = 0xC6FC;
    private const ushort TagForwardMatrix1 = 0xC714;
    private const ushort TagForwardMatrix2 = 0xC715;
    private const ushort TagProfileHueSatMapDims = 0xC6F9;
    private const ushort TagProfileHueSatMapData1 = 0xC6FA;
    private const ushort TagProfileHueSatMapData2 = 0xC6FB;
    private const ushort TagProfileLookTableDims = 0xC725;
    private const ushort TagProfileLookTableData = 0xC726;
    private const ushort TagProfileHueSatMapEncoding = 0xC7A3;
    private const ushort TagProfileLookTableEncoding = 0xC7A4;

    private const ushort TypeAscii = 2;
    private const ushort TypeShort = 3;
    private const ushort TypeLong = 4;
    private const ushort TypeSrational = 10;
    private const ushort TypeFloat = 11;

    private const int MatrixEntries = 9;
    private const int MaxStringBytes = 1024;
    private const int MaxToneCurvePoints = 4096;

    // BuildTable multiplies a table's three dimensions together in unchecked 64-bit arithmetic to get
    // the data tag's expected float count. The specification's own floors on ReadDims (hue >= 1,
    // saturation >= 2, value >= 1) permit dimensions whose product wraps past 2^64 back to a small
    // number -- including exactly zero, which then matches an empty data tag and lets BuildTable
    // construct a table over a zero-length array. The whole file is capped at FormatCaps.DcpBytes, so
    // no data tag this reader would accept can back more cells than that many bytes hold once each
    // cell's three floats are accounted for.
    private const long MaxTableCells = FormatCaps.DcpBytes / 4 / 3;

    public static DcpProfile Read(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > FormatCaps.DcpBytes)
        {
            throw new MalformedFileException(
                $"Camera profile of {bytes.Length} bytes exceeds the {FormatCaps.DcpBytes}-byte cap."
            );
        }

        var header = new SafeBinaryReader(bytes);
        if (!header.ReadBytes(2).SequenceEqual("II"u8))
        {
            throw new MalformedFileException(
                "Not a camera profile: missing the little-endian 'II' byte order mark at 0."
            );
        }

        ushort magic = header.ReadU16LE();
        if (magic != DcpMagic)
        {
            throw new MalformedFileException(
                $"Not a camera profile: magic 0x{magic:X4} at 2 is not 0x{DcpMagic:X4}."
            );
        }

        uint ifdOffset = header.ReadU32LE();
        var ifd = ReaderAt(bytes, ifdOffset);
        int entryCount = ifd.ReadU16LE();
        if (entryCount > FormatCaps.DcpIfdEntries)
        {
            throw new MalformedFileException(
                $"Camera profile declares {entryCount} IFD entries, over the "
                    + $"{FormatCaps.DcpIfdEntries}-entry cap."
            );
        }

        string profileName = "";
        string uniqueCameraModel = "";
        int illuminant1 = 0;
        int illuminant2 = 0;
        float[]? colorMatrix1 = null;
        float[]? colorMatrix2 = null;
        float[]? forwardMatrix1 = null;
        float[]? forwardMatrix2 = null;
        var toneCurve = ImmutableArray<PointD>.Empty;
        (int H, int S, int V)? hueSatMapDims = null;
        float[]? hueSatMapData1 = null;
        float[]? hueSatMapData2 = null;
        (int H, int S, int V)? lookTableDims = null;
        float[]? lookTableData = null;
        int hueSatMapEncoding = 0;
        int lookTableEncoding = 0;

        for (int i = 0; i < entryCount; i++)
        {
            // A value sits inline in the entry's own last four bytes when it fits there, and at an
            // offset into the file otherwise, which is why the inline address is computed rather
            // than read.
            long inlineAt = (long)ifdOffset + 2 + ((long)i * 12) + 8;

            ushort tag = ifd.ReadU16LE();
            ushort type = ifd.ReadU16LE();
            uint count = ifd.ReadU32LE();

            int unit = TypeSize(type);
            if (unit == 0)
            {
                ifd.Skip(4); // a type this version has no size for: skipped, not an error
                continue;
            }

            long size = (long)unit * count;
            long valueAt;
            if (size <= 4)
            {
                valueAt = inlineAt;
                ifd.Skip(4);
            }
            else
            {
                valueAt = ifd.ReadU32LE();
            }

            if (valueAt + size > bytes.Length)
            {
                throw new MalformedFileException(
                    $"Camera profile tag 0x{tag:X4} points at {valueAt}+{size}, past its "
                        + $"{bytes.Length}-byte input."
                );
            }

            // Every tag this version does not read is skipped rather than refused: real profiles
            // carry calibration signatures and embed policies that mean nothing here.
            switch (tag)
            {
                case TagProfileName:
                    profileName = ReadAscii(bytes, type, valueAt, count, tag);
                    break;
                case TagUniqueCameraModel:
                    uniqueCameraModel = ReadAscii(bytes, type, valueAt, count, tag);
                    break;
                case TagCalibrationIlluminant1:
                    illuminant1 = ReadShort(bytes, type, valueAt, count, tag);
                    break;
                case TagCalibrationIlluminant2:
                    illuminant2 = ReadShort(bytes, type, valueAt, count, tag);
                    break;
                case TagColorMatrix1:
                    colorMatrix1 = ReadMatrix(bytes, type, valueAt, count, tag);
                    break;
                case TagColorMatrix2:
                    colorMatrix2 = ReadMatrix(bytes, type, valueAt, count, tag);
                    break;
                case TagForwardMatrix1:
                    forwardMatrix1 = ReadMatrix(bytes, type, valueAt, count, tag);
                    break;
                case TagForwardMatrix2:
                    forwardMatrix2 = ReadMatrix(bytes, type, valueAt, count, tag);
                    break;
                case TagProfileToneCurve:
                    toneCurve = ReadToneCurve(bytes, type, valueAt, count, tag);
                    break;
                case TagProfileHueSatMapDims:
                    hueSatMapDims = ReadDims(bytes, type, valueAt, count, tag);
                    break;
                case TagProfileHueSatMapData1:
                    hueSatMapData1 = ReadFloats(bytes, type, valueAt, count, tag);
                    break;
                case TagProfileHueSatMapData2:
                    hueSatMapData2 = ReadFloats(bytes, type, valueAt, count, tag);
                    break;
                case TagProfileLookTableDims:
                    lookTableDims = ReadDims(bytes, type, valueAt, count, tag);
                    break;
                case TagProfileLookTableData:
                    lookTableData = ReadFloats(bytes, type, valueAt, count, tag);
                    break;
                case TagProfileHueSatMapEncoding:
                    hueSatMapEncoding = ReadEncoding(bytes, type, valueAt, count, tag);
                    break;
                case TagProfileLookTableEncoding:
                    lookTableEncoding = ReadEncoding(bytes, type, valueAt, count, tag);
                    break;
                default:
                    break;
            }
        }

        if (colorMatrix1 is null)
        {
            throw new MalformedFileException(
                $"Camera profile carries no ColorMatrix1 (tag 0x{TagColorMatrix1:X4})."
            );
        }

        // Dims and data are separate tags and the IFD may present them in either order, so the tables
        // are assembled here rather than inside the switch.
        //
        // The specification allows one HueSatMap, used at every temperature; it does not allow a
        // second without a first, because data2 only has meaning relative to data1 -- the two
        // interpolate against each other by illuminant -- so a data2-only profile would have no
        // illuminant-1 counterpart to interpolate against.
        // Checked here, on the RAW tag presence, ahead of BuildTable: dims and data are independent
        // tags, so when dims is present but data1 is absent, building map 1 first would throw
        // BuildTable's generic "dims with no data" for data1's own absence before this fault ever got
        // its own, more specific message.
        if (hueSatMapData1 is null && hueSatMapData2 is not null)
        {
            throw new MalformedFileException(
                $"Camera profile carries ProfileHueSatMapData2 (tag 0x{TagProfileHueSatMapData2:X4}) "
                    + $"with no ProfileHueSatMapData1 (tag 0x{TagProfileHueSatMapData1:X4})."
            );
        }
        var hueSatMap1 = BuildTable(
            hueSatMapDims,
            hueSatMapData1,
            hueSatMapEncoding,
            TagProfileHueSatMapDims,
            TagProfileHueSatMapData1
        );
        // Map 2's dims are passed as null when map 2's data is absent, so a single-illuminant profile
        // (dims present, only data1 present) returns null for map 2 through the both-null early
        // return rather than throwing "dimensions with no data" -- map 1's call above still throws
        // that for a genuinely dims-without-data profile.
        var hueSatMap2 = BuildTable(
            hueSatMapData2 is null ? null : hueSatMapDims,
            hueSatMapData2,
            hueSatMapEncoding,
            TagProfileHueSatMapDims,
            TagProfileHueSatMapData2
        );
        var lookTable = BuildTable(
            lookTableDims,
            lookTableData,
            lookTableEncoding,
            TagProfileLookTableDims,
            TagProfileLookTableData
        );

        return new DcpProfile(
            profileName,
            uniqueCameraModel,
            illuminant1,
            illuminant2,
            colorMatrix1,
            colorMatrix2,
            forwardMatrix1,
            forwardMatrix2,
            toneCurve,
            hueSatMap1,
            hueSatMap2,
            lookTable
        );
    }

    private static float[] ReadMatrix(
        ReadOnlySpan<byte> bytes,
        ushort type,
        long valueAt,
        uint count,
        ushort tag
    )
    {
        if (type != TypeSrational)
        {
            throw new MalformedFileException(
                $"Camera profile tag 0x{tag:X4} at {valueAt} has type {type}, not SRATIONAL."
            );
        }
        // A four-channel body's matrix has twelve entries. Truncating it to nine would silently
        // render through the wrong coefficients, so a matrix that is not 3x3 is refused outright.
        if (count != MatrixEntries)
        {
            throw new MalformedFileException(
                $"Camera profile tag 0x{tag:X4} at {valueAt} has {count} entries, not {MatrixEntries}."
            );
        }

        var r = ReaderAt(bytes, valueAt);
        var matrix = new float[MatrixEntries];
        for (int i = 0; i < MatrixEntries; i++)
        {
            int numerator = r.ReadI32LE();
            int denominator = r.ReadI32LE();
            if (denominator == 0)
            {
                throw new MalformedFileException(
                    $"Camera profile tag 0x{tag:X4} entry {i} at {valueAt} has a zero denominator."
                );
            }
            matrix[i] = (float)((double)numerator / denominator);
        }
        return matrix;
    }

    private static (int H, int S, int V) ReadDims(
        ReadOnlySpan<byte> bytes,
        ushort type,
        long valueAt,
        uint count,
        ushort tag
    )
    {
        if (type != TypeLong)
        {
            throw new MalformedFileException(
                $"Camera profile tag 0x{tag:X4} at {valueAt} has type {type}, not LONG."
            );
        }
        if (count != 3)
        {
            throw new MalformedFileException(
                $"Camera profile tag 0x{tag:X4} at {valueAt} has {count} entries, not 3."
            );
        }

        var r = ReaderAt(bytes, valueAt);
        int hue = r.ReadI32LE();
        int saturation = r.ReadI32LE();
        int value = r.ReadI32LE();
        // The specification's own bounds. A saturation axis of one division cannot interpolate at
        // all, which is why it is the one axis with a floor of two.
        if (hue < 1 || saturation < 2 || value < 1)
        {
            throw new MalformedFileException(
                $"Camera profile tag 0x{tag:X4} declares dimensions ({hue}, {saturation}, {value}); "
                    + "the specification requires hue >= 1, saturation >= 2 and value >= 1."
            );
        }
        long cells = (long)hue * saturation; // cannot overflow: both are <= int.MaxValue
        if (cells > MaxTableCells || value > MaxTableCells / cells) // cells >= 2 here: divide is safe
        {
            throw new MalformedFileException(
                $"Camera profile tag 0x{tag:X4} declares dimensions ({hue}, {saturation}, {value}); "
                    + $"their product exceeds the {MaxTableCells}-cell bound this file's size permits."
            );
        }
        return (hue, saturation, value);
    }

    private static float[] ReadFloats(
        ReadOnlySpan<byte> bytes,
        ushort type,
        long valueAt,
        uint count,
        ushort tag
    )
    {
        if (type != TypeFloat)
        {
            throw new MalformedFileException(
                $"Camera profile tag 0x{tag:X4} at {valueAt} has type {type}, not FLOAT."
            );
        }

        var r = ReaderAt(bytes, valueAt);
        var values = new float[count];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = BitConverter.Int32BitsToSingle(r.ReadI32LE());
        }
        return values;
    }

    private static int ReadEncoding(
        ReadOnlySpan<byte> bytes,
        ushort type,
        long valueAt,
        uint count,
        ushort tag
    )
    {
        if (type != TypeLong || count != 1)
        {
            throw new MalformedFileException(
                $"Camera profile tag 0x{tag:X4} at {valueAt} has type {type} and {count} entries; "
                    + "the specification defines one LONG."
            );
        }

        var r = ReaderAt(bytes, valueAt);
        int encoding = r.ReadI32LE();
        if (encoding is not (0 or 1))
        {
            throw new MalformedFileException(
                $"Camera profile tag 0x{tag:X4} declares encoding {encoding}; the specification "
                    + "defines 0 (linear) and 1 (sRGB)."
            );
        }
        return encoding;
    }

    private static DcpColorTable? BuildTable(
        (int H, int S, int V)? dims,
        float[]? data,
        int encoding,
        ushort dimsTag,
        ushort dataTag
    )
    {
        if (dims is null && data is null)
            return null;
        if (dims is null)
        {
            throw new MalformedFileException(
                $"Camera profile carries tag 0x{dataTag:X4} with no dimensions "
                    + $"(tag 0x{dimsTag:X4})."
            );
        }
        if (data is null)
        {
            throw new MalformedFileException(
                $"Camera profile carries dimensions (tag 0x{dimsTag:X4}) with no data "
                    + $"(tag 0x{dataTag:X4})."
            );
        }
        var (h, s, v) = dims.Value;
        long expected = (long)h * s * v * 3;
        if (data.Length != expected)
        {
            throw new MalformedFileException(
                $"Camera profile tag 0x{dataTag:X4} has {data.Length} values; dimensions "
                    + $"({h}, {s}, {v}) require {expected}."
            );
        }
        return new DcpColorTable(h, s, v, (DcpTableEncoding)encoding, data);
    }

    private static ImmutableArray<PointD> ReadToneCurve(
        ReadOnlySpan<byte> bytes,
        ushort type,
        long valueAt,
        uint count,
        ushort tag
    )
    {
        if (type != TypeFloat)
        {
            throw new MalformedFileException(
                $"Camera profile tag 0x{tag:X4} at {valueAt} has type {type}, not FLOAT."
            );
        }
        // The curve is stored as x,y pairs, so an odd float count is a profile that cannot be read
        // as points at all.
        if (count % 2 != 0 || count / 2 > MaxToneCurvePoints)
        {
            throw new MalformedFileException(
                $"Camera profile tag 0x{tag:X4} at {valueAt} declares {count} tone-curve floats."
            );
        }

        var r = ReaderAt(bytes, valueAt);
        var points = ImmutableArray.CreateBuilder<PointD>((int)(count / 2));
        double previousX = double.NegativeInfinity;
        for (int i = 0; i < count / 2; i++)
        {
            float x = BitConverter.Int32BitsToSingle(r.ReadI32LE());
            float y = BitConverter.Int32BitsToSingle(r.ReadI32LE());
            // ⚠ The spline downstream divides by the gaps between neighbouring X values, and neither
            // failure it produces is loud. MEASURED on an 8193-entry table: a duplicate X, or a
            // non-finite X or Y, makes every one of the 8193 entries NaN -- Math.Clamp propagates NaN
            // rather than catching it, and a monotonicity check cannot see it either, because every
            // comparison against NaN is false. A DESCENDING X is worse in the other direction: the
            // table comes out finite and silently non-monotonic, so the picture renders through a
            // curve that folds back on itself. Either way the table then feeds every pixel. A profile
            // is a user-supplied file, so the guard belongs here, where it can still be refused, and
            // not at the point of division.
            if (!float.IsFinite(x) || !float.IsFinite(y))
            {
                throw new MalformedFileException(
                    $"Camera profile tag 0x{tag:X4} at {valueAt} has a non-finite tone-curve "
                        + $"coordinate at point {i}."
                );
            }
            if (x <= previousX)
            {
                throw new MalformedFileException(
                    $"Camera profile tag 0x{tag:X4} at {valueAt} has tone-curve X values that do not "
                        + $"increase: point {i} is at {x}, after {previousX}."
                );
            }
            previousX = x;
            points.Add(new PointD(x, y));
        }
        return points.MoveToImmutable();
    }

    private static string ReadAscii(
        ReadOnlySpan<byte> bytes,
        ushort type,
        long valueAt,
        uint count,
        ushort tag
    )
    {
        if (type != TypeAscii)
        {
            throw new MalformedFileException(
                $"Camera profile tag 0x{tag:X4} at {valueAt} has type {type}, not ASCII."
            );
        }
        if (count > MaxStringBytes)
        {
            throw new MalformedFileException(
                $"Camera profile tag 0x{tag:X4} at {valueAt} declares {count} bytes, over the "
                    + $"{MaxStringBytes}-byte cap."
            );
        }

        var r = ReaderAt(bytes, valueAt);
        var text = r.ReadBytes((int)count);
        int nul = text.IndexOf((byte)0);
        return Encoding.ASCII.GetString(nul < 0 ? text : text[..nul]);
    }

    private static int ReadShort(
        ReadOnlySpan<byte> bytes,
        ushort type,
        long valueAt,
        uint count,
        ushort tag
    )
    {
        if (type != TypeShort || count != 1)
        {
            throw new MalformedFileException(
                $"Camera profile tag 0x{tag:X4} at {valueAt} is not a single SHORT (type {type}, "
                    + $"count {count})."
            );
        }

        var r = ReaderAt(bytes, valueAt);
        return r.ReadU16LE();
    }

    private static SafeBinaryReader ReaderAt(ReadOnlySpan<byte> bytes, long offset)
    {
        if (offset < 0 || offset > bytes.Length)
        {
            throw new MalformedFileException(
                $"Camera profile offset {offset} is outside its {bytes.Length}-byte input."
            );
        }
        return new SafeBinaryReader(bytes[(int)offset..]);
    }

    private static int TypeSize(ushort type) =>
        type switch
        {
            1 or 2 or 6 or 7 => 1, // BYTE, ASCII, SBYTE, UNDEFINED
            3 or 8 => 2, // SHORT, SSHORT
            4 or 9 or 11 => 4, // LONG, SLONG, FLOAT
            5 or 10 or 12 => 8, // RATIONAL, SRATIONAL, DOUBLE
            _ => 0,
        };
}
