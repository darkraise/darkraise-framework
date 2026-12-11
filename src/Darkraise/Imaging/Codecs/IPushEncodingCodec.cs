namespace Darkraise.Imaging.Codecs;

// A codec that takes an animation's frames one at a time, so a caller that produces frames as it decodes never holds
// the whole sequence.
internal interface IPushEncodingCodec
{
    // Starts a sequence written to output. The options are the codec's own, or EncoderOptions for its defaults.
    IPushEncodeSession BeginPush(Stream output, EncoderOptions options, CancellationToken cancellationToken);
}

// One sequence being encoded. Add refuses a frame Encode would refuse, with the same exception; after any exception the
// output is to be discarded.
internal interface IPushEncodeSession : IDisposable
{
    // Encodes one frame; the caller may reuse its buffer once this returns. Returns the encoded bytes the session now
    // retains in memory beyond what it has written to the output.
    long Add(EncodeFrame frame);

    // Writes everything retained, releasing each held frame as it is written, and ends the file.
    void Finish();
}
