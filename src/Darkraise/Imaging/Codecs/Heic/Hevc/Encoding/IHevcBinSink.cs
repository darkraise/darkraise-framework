namespace Darkraise.Imaging.Codecs.Heic.Hevc.Encoding;

// Where the syntax writer sends its bins, so the search counts exactly what the bitstream writer codes. The two
// implementations are structs, which the generic writer is specialised for.
internal interface IHevcBinSink
{
    // A context coded bin; context is an index of HevcContexts, value 0 or 1.
    void Bin(int context, int value);

    // count bypass bins, 0 to 32, from the highest bit of the low count bits of value.
    void Bypass(uint value, int count);

    // end_of_slice_segment_flag and its like.
    void Terminate(int value);
}
