// Origin: https://www.libraw.org LibRaw/src/decoders/crx.cpp (crxParseImageHeader)
// Version: 0.22.1, ported to C#.
// Licence: Copyright 2018-2019 Alexey Danilchenko, 2019 Alex Tutubalin, LibRaw LLC, CDDL-1.0 of its two licences (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;

namespace Darkraise.Imaging.Formats.Raw.LibRaw;

internal static partial class CrxDecoder
{
    private const int SignedEncoding = 1;
    private const int TransformedEncoding = 3;

    /// <summary>What a track's CMP1 box says of its picture. Sizes are of the whole picture, not of a plane.</summary>
    internal sealed record Header
    {
        private const int Size = 32;
        private const int FirstVersion = 0x100;
        public const int QuantizerVersion = 0x200;

        private const int LargestPlane = 0x7FFF;

        public required int Version { get; init; }

        public required int Width { get; init; }

        public required int Height { get; init; }

        public required int TileWidth { get; init; }

        public required int TileHeight { get; init; }

        /// <summary>The bits of a sample.</summary>
        public required int Bits { get; init; }

        /// <summary>4, one for each place of the mosaic, or 1.</summary>
        public required int Planes { get; init; }

        /// <summary>Which place of a 2x2 cell plane 0 has: 0-3 for the top left, top right, bottom left, bottom right.</summary>
        public required int MosaicLayout { get; init; }

        /// <summary>0 for unsigned samples, 1 for signed ones, 3 for planes that hold a colour transform of the mosaic.</summary>
        public required int Encoding { get; init; }

        /// <summary>The wavelet levels, 0-3; none is lossless.</summary>
        public required int Levels { get; init; }

        /// <summary>The bits of a sample behind the colour transform.</summary>
        public required int TransformedBits { get; init; }

        /// <summary>The bytes at the start of the stream that hold the tiles' headers.</summary>
        public required long TableBytes { get; init; }

        /// <summary>The bands of a plane: three a level and the low one.</summary>
        public int Bands => 3 * Levels + 1;

        /// <summary>Reads the payload of a CMP1 box and checks what the decoder relies on.</summary>
        /// <exception cref="Darkraise.IO.UnsupportedFormatException">A form no camera is known to write.</exception>
        /// <exception cref="Darkraise.IO.MalformedFileException">Sizes that contradict each other.</exception>
        public static Header Read(ReadOnlySpan<byte> payload)
        {
            if (payload.Length < Size)
                throw new MalformedFileException($"The CRX header holds {payload.Length} bytes of {Size}.");

            int bits = payload[24];
            int planes = payload[25] >> 4;
            uint width = BinaryPrimitives.ReadUInt32BigEndian(payload[8..]);
            uint height = BinaryPrimitives.ReadUInt32BigEndian(payload[12..]);
            uint tileWidth = BinaryPrimitives.ReadUInt32BigEndian(payload[16..]);
            uint tileHeight = BinaryPrimitives.ReadUInt32BigEndian(payload[20..]);
            int scale = planes == 4 ? 2 : 1;
            if (width > LargestPlane * scale || height > LargestPlane * scale || tileWidth > width || tileHeight > height)
                throw Sizes();

            var header = new Header
            {
                Version = BinaryPrimitives.ReadUInt16BigEndian(payload[4..]),
                Width = (int)width,
                Height = (int)height,
                TileWidth = (int)tileWidth,
                TileHeight = (int)tileHeight,
                Bits = bits,
                Planes = planes,
                MosaicLayout = payload[25] & 15,
                Encoding = payload[26] >> 4,
                Levels = payload[26] & 15,
                TransformedBits = ReadTransformedBits(payload, bits, planes),
                TableBytes = BinaryPrimitives.ReadUInt32BigEndian(payload[28..]),
            };
            header.CheckForm();
            if (((header.Width | header.Height | header.TileWidth | header.TileHeight) & (scale - 1)) != 0)
                throw Sizes();
            return header;

            MalformedFileException Sizes() =>
                new($"The CRX picture of {width}x{height} in tiles of {tileWidth}x{tileHeight} is not possible.");
        }

        private static int ReadTransformedBits(ReadOnlySpan<byte> payload, int bits, int planes)
        {
            bool isExtended = payload.Length > 56 && payload[32] >> 7 != 0 && planes == 4;
            return isExtended && (payload[56] >> 6 & 1) != 0 && payload.Length > 84 ? payload[84] : bits;
        }

        private void CheckForm()
        {
            if (Version is not (FirstVersion or QuantizerVersion))
                throw new UnsupportedFormatException($"CRX of version 0x{Version:X} is not supported.");
            if (Encoding is not (0 or SignedEncoding or TransformedEncoding))
                throw new UnsupportedFormatException($"CRX of encoding {Encoding} is not supported.");
            if (Levels > 3)
                throw new UnsupportedFormatException($"CRX of {Levels} wavelet levels is not supported.");

            int mostBits = Encoding == SignedEncoding ? 15 : 14;
            bool isKnown = Planes switch
            {
                1 => Bits == 8 && MosaicLayout == 0 && Encoding == 0,
                4 => Bits > 8 && Bits <= mostBits && MosaicLayout <= 3 && TransformedBits is > 8 and <= 16,
                _ => false,
            };
            if (!isKnown)
            {
                throw new UnsupportedFormatException(
                    $"CRX of {Planes} planes of {Bits} bits, mosaic {MosaicLayout} and encoding {Encoding} is not supported."
                );
            }
        }
    }
}
