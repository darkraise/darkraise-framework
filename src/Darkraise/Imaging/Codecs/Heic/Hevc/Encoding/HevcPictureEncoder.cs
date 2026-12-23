// Origin: https://github.com/ultravideo/kvazaar/blob/v2.3.1/src/encoderstate.c
// Version: Kvazaar 2.3.1, ported to C#.
// Licence: BSD 3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Heic.Hevc.Bitstream;
using Darkraise.Imaging.Codecs.Heic.Hevc.Entropy;

namespace Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;

// Codes pictures as one IDR slice each. An instance serves one thread and pictures of one size and chroma format, one
// after another, in the memory the first of them took.
internal sealed class HevcPictureEncoder(HevcEncoderSettings settings)
{
    private HevcEncoderPicture? _picture;

    // Codes one picture alone.
    internal static HevcEncodedPicture Encode(
        HevcEncoderInput input,
        HevcEncoderSettings settings,
        CancellationToken cancellationToken,
        Action<HevcEncoderPicture>? finished = null
    )
    {
        ArgumentNullException.ThrowIfNull(settings);
        return new HevcPictureEncoder(settings).Encode(input, cancellationToken, finished);
    }

    // Runs on the calling thread. For each CTU in raster order it searches, chooses SAO and codes, checking
    // cancellationToken before each. The slice equals Kvazaar's for the same planes, QP and effort byte for byte, followed
    // by cabac_zero_words when its bins need them (HevcBitWriter.ToNalUnit), which Kvazaar does not write; the parameter
    // sets are HevcParameterSets'. finished is a test's: it gets the picture after its last CTU, whose Deblocked with Sao
    // applied is what a decoder must give, and which the next call overwrites.
    internal HevcEncodedPicture Encode(
        HevcEncoderInput input,
        CancellationToken cancellationToken,
        Action<HevcEncoderPicture>? finished = null
    )
    {
        ArgumentNullException.ThrowIfNull(input);
        cancellationToken.ThrowIfCancellationRequested();
        byte[] vps = HevcParameterSets.Vps(input, settings);
        byte[] sps = HevcParameterSets.Sps(input, settings);
        byte[] pps = HevcParameterSets.Pps(settings);
        var output = new HevcBitWriter();
        HevcParameterSets.WriteSliceHeader(output, input, settings);
        // Nothing but the source has to go: no stage reads a cell, a reconstructed sample or an SAO parameter that has not
        // been written for the picture at hand.
        if (_picture is null)
            _picture = new HevcEncoderPicture(input, settings);
        else
            _picture.Load(input);
        EncodeSliceData(output, _picture, cancellationToken);
        finished?.Invoke(_picture);
        return new HevcEncodedPicture(vps, sps, pps, output.ToNalUnit(HevcNalTypes.IdrWRadl));
    }

    // One set of context states serves the slice: the coder adapts them, and each CTU's searches read them as the CTU
    // before left them.
    private static void EncodeSliceData(HevcBitWriter output, HevcEncoderPicture picture, CancellationToken cancellationToken)
    {
        byte[] contexts = new byte[HevcContexts.Count];
        HevcContexts.Initialize(contexts, picture.Settings.Qp);
        var writer = new HevcCabacWriter(output, contexts);
        var search = new HevcCtuSearch(picture);
        var saoSearch = new HevcSaoSearch(picture);
        var ctu = new HevcCtu();
        int last = (picture.WidthInCtus * picture.HeightInCtus) - 1;
        for (int index = 0; index <= last; index++)
        {
            HeicCheckpoints.Check(HeicCheckpoint.EncodeCtu, index, cancellationToken);
            (int row, int column) = Math.DivRem(index, picture.WidthInCtus);
            ctu.X = column * HevcCtu.Size;
            ctu.Y = row * HevcCtu.Size;
            search.Search(ctu, contexts);
            saoSearch.Search(ctu, contexts);
            HevcEncoderSyntax.CodingTreeUnit(ref writer, picture, ctu);
            writer.Terminate(index == last ? 1 : 0);
        }

        writer.Finish();
    }
}

// The NAL units of a coded picture, without start codes or lengths.
internal sealed record HevcEncodedPicture(byte[] Vps, byte[] Sps, byte[] Pps, byte[] Slice);
