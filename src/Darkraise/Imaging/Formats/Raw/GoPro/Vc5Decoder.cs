// Origin: https://github.com/gopro/gpr (source/lib/vc5_decoder/decoder.c)
// Version: commit 446c736a38fb14f51343605c0780d347dc602f89, ported to C#.
// Licence: MIT, Copyright 2018 GoPro, Inc. (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Formats.Raw.Demosaic;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.GoPro;

/// <summary>Decodes the VC-5 image of a GPR, the DNG of GoPro's cameras with compression 9.</summary>
internal static class Vc5Decoder
{
    // Pairs of the picture's rows.
    private const int PairsPerBand = 16;

    /// <summary>Decodes one strip or tile that holds the whole picture; its four planes run on the context's workers.</summary>
    /// <param name="source">The file.</param>
    /// <param name="offset">The stream's first byte.</param>
    /// <param name="length">The stream's bytes, inside the file.</param>
    /// <param name="mosaic">
    /// The 2x2 pattern: with red first the samples are of 14 bits, with green and then blue first of 12. Another is refused.
    /// </param>
    /// <param name="frame">
    /// An integer frame of one channel in the picture's size, both sides even; the stream must state the same. Its white level
    /// must be one of samples of that depth, which nothing in the stream states. Every row is written, by several workers at
    /// once.
    /// </param>
    /// <param name="context">The decode.</param>
    /// <exception cref="MalformedFileException">The stream is damaged or of another size.</exception>
    /// <exception cref="UnsupportedFormatException">The stream has a form GoPro's cameras do not write.</exception>
    /// <exception cref="ImageLimitExceededException">The decode needs more memory than the limits leave beside the frame.</exception>
    public static void Decode(
        IByteSource source,
        long offset,
        long length,
        RawMosaic mosaic,
        RawFrame frame,
        RawDecodeContext context
    )
    {
        Vc5Samples samples = SamplesOf(mosaic, frame.Facts.Levels.White[0]);
        (int width, int height) = (frame.Width / 2, frame.Height / 2);
        (int lastWidth, int lastHeight) = BandSize(width, height, Vc5Stream.Levels - 1);
        if ((frame.Width & 1) != 0 || (frame.Height & 1) != 0 || Math.Min(lastWidth, lastHeight) < Vc5Wavelet.LeastSide)
        {
            throw new UnsupportedFormatException(
                $"VC-5 pictures of {frame.Width}x{frame.Height} are not read: both sides must be even and larger than 32."
            );
        }

        var stream = Vc5Stream.Read(source, offset, length, frame.Width, frame.Height, context);
        CheckLowpass(stream, (long)lastWidth * lastHeight);
        int pairWorkers = context.WorkersBeside(frame, ComponentBytes(width, height), PairBytes(frame), Bands(height));
        DecodeComponents(source, stream, frame, context);
        Convert(samples, frame, pairWorkers, context);
    }

    private static Vc5Samples SamplesOf(RawMosaic mosaic, double white)
    {
        (bool isRedFirst, int bits) = mosaic switch
        {
            { Columns: 2, Rows: 2, Colors: [0, 1, 1, 2] } => (true, 14),
            { Columns: 2, Rows: 2, Colors: [1, 2, 0, 1] } => (false, 12),
            _ => throw new UnsupportedFormatException(
                $"VC-5 samples of a {mosaic.Columns}x{mosaic.Rows} mosaic of the colours {string.Join(' ', mosaic.Colors)} are not read."
            ),
        };
        return white < 1 << bits && white >= 1 << (bits - 1)
            ? new Vc5Samples(isRedFirst, bits)
            : throw new UnsupportedFormatException($"VC-5 samples of {bits} bits with a white level of {white} are not read.");
    }

    private static (int Width, int Height) BandSize(int width, int height, int level)
    {
        for (int i = 0; i <= level; i++)
            (width, height) = ((width + 1) / 2, (height + 1) / 2);
        return (width, height);
    }

    private static void CheckLowpass(Vc5Stream stream, long coefficients)
    {
        for (int component = 0; component < Vc5Stream.Components; component++)
        {
            Vc5Subband band = stream[component, 0];
            if (band.Length * 8L < coefficients * band.Precision)
            {
                throw new MalformedFileException(
                    $"A VC-5 lowpass band has {band.Length} bytes for {coefficients} coefficients of {band.Precision} bits."
                );
            }
        }
    }

    // The components take a window of the file for each subband and a few rows of each, whatever the number of workers.
    private static long ComponentBytes(int width, int height)
    {
        long component = Vc5Stream.Subbands * RawBitReader.WindowBytes + (Vc5Stream.Subbands - 1) * Vc5Highpass.TableBytes;
        for (int level = 0; level < Vc5Stream.Levels; level++)
            component += Vc5Wavelet.BufferBytes(BandSize(width, height, level).Width);
        return Vc5Stream.Components * component;
    }

    // The failure of the first component that has one is reported, whatever the number of workers, so a component is given up
    // only when one before it has failed.
    private static void DecodeComponents(IByteSource source, Vc5Stream stream, RawFrame frame, RawDecodeContext context)
    {
        var components = new Vc5Rows[Vc5Stream.Components];
        var failures = new ExceptionDispatchInfo?[components.Length];
        int next = -1;
        int failedAt = int.MaxValue;
        var gate = new Lock();

        void Work(int worker)
        {
            while (Interlocked.Increment(ref next) is var component && component < components.Length)
            {
                try
                {
                    for (int y = 0; y < frame.Height / 2 && Volatile.Read(ref failedAt) > component; y++)
                    {
                        context.CancellationToken.ThrowIfCancellationRequested();
                        components[component].Read(MemoryMarshal.Cast<ushort, short>(ComponentRow(frame, component, y)));
                    }
                }
                catch (Exception e)
                {
                    failures[component] = ExceptionDispatchInfo.Capture(e);
                    lock (gate)
                        failedAt = Math.Min(failedAt, component);
                }
            }
        }

        try
        {
            for (int component = 0; component < components.Length; component++)
                components[component] = Open(source, stream, component, frame, context);
            int workers = Math.Clamp(context.Workers, 1, components.Length);
            if (workers == 1)
                Work(0);
            else
                Parallel.For(0, workers, new ParallelOptions { MaxDegreeOfParallelism = workers }, Work);
        }
        finally
        {
            foreach (Vc5Rows? component in components)
                component?.Dispose();
        }

        context.CancellationToken.ThrowIfCancellationRequested();
        if (failedAt < components.Length)
            failures[failedAt]!.Throw();
    }

    private static Vc5Rows Open(IByteSource source, Vc5Stream stream, int component, RawFrame frame, RawDecodeContext context)
    {
        Vc5Rows rows = new Vc5Lowpass(source, stream[component, 0], context);
        int subband = 1;
        for (int level = Vc5Stream.Levels - 1; level >= 0; level--)
        {
            (int width, int height) = BandSize(frame.Width / 2, frame.Height / 2, level);
            Vc5Highpass Next() => new(source, stream[component, subband++], (long)width * height, context);
            rows = new Vc5Wavelet(rows, Next(), Next(), Next(), width, height, stream.IsPrescaled(level));
        }

        return rows;
    }

    // Until every component is there, two rows of the frame hold a row of each, one beside the other.
    private static Span<ushort> ComponentRow(RawFrame frame, int component, int y) =>
        frame.Row(2 * y + component / 2).Slice(component % 2 * (frame.Width / 2), frame.Width / 2);

    private static void Convert(Vc5Samples samples, RawFrame frame, int workers, RawDecodeContext context)
    {
        byte[][] buffers = new byte[workers][];
        int ready = 0;
        try
        {
            for (; ready < buffers.Length; ready++)
                buffers[ready] = CodecBuffers.Rent(PairBytes(frame));

            var runner = new BandRunner(Bands(frame.Height / 2), context.CancellationToken);
            runner.Run(buffers, (buffer, band) => Convert(samples, frame, runner, buffer, band), (_, _) => { });
        }
        finally
        {
            for (int i = 0; i < ready; i++)
                CodecBuffers.Return(buffers[i]);
        }
    }

    private static bool Convert(Vc5Samples samples, RawFrame frame, BandRunner runner, byte[] buffer, int band)
    {
        Span<ushort> held = MemoryMarshal.Cast<byte, ushort>(buffer.AsSpan(0, PairBytes(frame)));
        int width = frame.Width / 2;
        int end = Math.Min((band + 1) * PairsPerBand, frame.Height / 2);
        for (int y = band * PairsPerBand; y < end; y++)
        {
            if (!runner.Continue())
                return false;

            Span<ushort> upper = frame.Row(2 * y);
            Span<ushort> lower = frame.Row(2 * y + 1);
            upper.CopyTo(held);
            lower.CopyTo(held[frame.Width..]);
            samples.Convert(
                held[..width],
                held.Slice(width, width),
                held.Slice(2 * width, width),
                held.Slice(3 * width, width),
                upper,
                lower
            );
        }

        return true;
    }

    private static int Bands(int pairs) => (pairs + PairsPerBand - 1) / PairsPerBand;

    private static int PairBytes(RawFrame frame) => 2 * frame.Width * sizeof(ushort);
}
