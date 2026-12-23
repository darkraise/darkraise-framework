using Darkraise.Imaging.Codecs.Jbig2;

namespace Darkraise.Imaging.Tests.Codecs.Jbig2;

// Procedures that need no coded data. They record what each call gets. A region's or a refinement's coded bytes are its
// bitmap's rows; a dictionary gives white symbols of one pixel, a text region and a halftone a white bitmap.
internal sealed class Jbig2StandIn
{
    public Jbig2StandIn() =>
        Procedures = new Jbig2SegmentProcedures
        {
            Generic = (parameters, data, _) => Record(parameters, data, Rows(parameters.Width, parameters.Height, data)),
            Refinement = (parameters, data, _) =>
                Record(parameters, data, Rows(parameters.Reference.Width, parameters.Reference.Height, data)),
            SymbolDictionary = (parameters, data, _) =>
                Record(
                    parameters,
                    data,
                    new Jbig2SymbolDictionary(
                        [.. Enumerable.Range(0, (int)parameters.Exported).Select(_ => new Jbig2Bitmap(1, 1))],
                        parameters.Retain ? new Jbig2RetainedContexts([1], [2]) : null
                    )
                ),
            Text = (parameters, data, _) => Record(parameters, data, new Jbig2Bitmap(parameters.Width, parameters.Height)),
            Patterns = (parameters, data, _) =>
                Record<IReadOnlyList<Jbig2Bitmap>>(
                    parameters,
                    data,
                    [
                        .. Enumerable
                            .Range(0, (int)parameters.Count)
                            .Select(_ => new Jbig2Bitmap(parameters.Width, parameters.Height)),
                    ]
                ),
            Halftone = (parameters, data, _) => Record(parameters, data, new Jbig2Bitmap(parameters.Width, parameters.Height)),
            Table = (data, work) =>
            {
                Jbig2HuffmanTable table = Jbig2HuffmanTable.Read(data.Span, work);
                Tables.Add(table);
                return table;
            },
        };

    public Jbig2SegmentProcedures Procedures { get; }

    // The parameters of each call, in order, with the bytes it was given to decode.
    public List<(object Parameters, byte[] Data)> Calls { get; } = [];

    // The code tables read, in order.
    public List<Jbig2HuffmanTable> Tables { get; } = [];

    public T Parameters<T>(int index = 0) => Calls.Select(call => call.Parameters).OfType<T>().ElementAt(index);

    public byte[] Data<T>(int index = 0) => Calls.Where(call => call.Parameters is T).ElementAt(index).Data;

    public static Jbig2Bitmap Rows(int width, int height, ReadOnlyMemory<byte> data)
    {
        var bitmap = new Jbig2Bitmap(width, height);
        data[..Math.Min(data.Length, bitmap.Data.Length)].CopyTo(bitmap.Data);
        return bitmap;
    }

    private T Record<T>(object parameters, ReadOnlyMemory<byte> data, T result)
    {
        Calls.Add((parameters, data.ToArray()));
        return result;
    }
}
