namespace Darkraise.Video.H264;

/// <summary>What is kept of the macroblocks of a frame, because later pictures or the smoothing of its edges need it.</summary>
/// <remarks>
/// Macroblocks of fields stand where those of a frame would: the one of the upper field above that of the lower one, of which
/// each covers both. Blocks stand row by row in their macroblock.
/// </remarks>
internal sealed class H264Motion(int macroblocks)
{
    /// <summary>For both lists from where each block of 4 by 4 comes.</summary>
    internal Vector[][] Vectors { get; } = [new Vector[macroblocks * 16], new Vector[macroblocks * 16]];

    /// <summary>For both lists which reference each block of 8 by 8 comes from; -1 for none.</summary>
    internal sbyte[][] Indexes { get; } = [new sbyte[macroblocks * 4], new sbyte[macroblocks * 4]];

    /// <summary>The same as the number of the picture; -1 for none.</summary>
    internal int[][] Pictures { get; } = [new int[macroblocks * 4], new int[macroblocks * 4]];

    internal H264BlockKind[] Kinds { get; } = new H264BlockKind[macroblocks];

    /// <summary>Makes all macroblocks ones without motion.</summary>
    internal void Clear()
    {
        Kinds.AsSpan().Fill(H264BlockKind.Intra16);
        for (int list = 0; list < 2; list++)
        {
            Vectors[list].AsSpan().Clear();
            Indexes[list].AsSpan().Fill(-1);
            Pictures[list].AsSpan().Fill(-1);
        }
    }
}

/// <summary>What a macroblock is.</summary>
[Flags]
internal enum H264BlockKind : ushort
{
    None = 0,
    Intra4 = 1,
    Intra8 = 2,
    Intra16 = 4,

    /// <summary>Its samples are told as they are.</summary>
    Plain = 8,
    Intra = Intra4 | Intra8 | Intra16 | Plain,

    /// <summary>It belongs to a field.</summary>
    Field = 16,
    Skipped = 32,

    /// <summary>All its motion follows from others.</summary>
    Direct = 64,

    /// <summary>Its coefficients are those of 8 by 8.</summary>
    Large = 128,
}

/// <summary>A frame, or the fields of it that there are, while others are made from it or it waits to be shown.</summary>
internal sealed class H264Frame(int id, Picture<ushort>? samples, H264Motion motion)
{
    internal const int Top = 1;
    internal const int Bottom = 2;
    internal const int Both = 3;

    private readonly int[] _orders = new int[2];

    internal int Id => id;

    /// <summary>The samples; null for a frame that was left out.</summary>
    internal Picture<ushort>? Samples => samples;

    internal H264Motion Motion => motion;

    /// <summary>Which fields there are.</summary>
    internal int Coded { get; set; }

    /// <summary>Which fields others may be made from until they are the oldest ones.</summary>
    internal int ShortTerm { get; set; }

    /// <summary>Which fields others may be made from until a command says otherwise.</summary>
    internal int LongTerm { get; set; }

    internal int Number { get; set; }

    /// <summary>The number as seen from the picture that is decoded: those before the count began anew are below 0.</summary>
    internal int NumberWrapped { get; set; }

    internal int LongIndex { get; set; }

    internal bool IsWaiting { get; set; }

    /// <summary>Whether its fields were coded one after the other.</summary>
    internal bool IsOfFields { get; set; }

    internal bool IsKey { get; set; }

    /// <summary>Whether it is not shown, because it is made from pictures that nobody has.</summary>
    internal bool IsHidden { get; set; }

    internal TimeSpan Time { get; set; }

    internal TimeSpan Duration { get; set; }

    /// <summary>When a field, or the first of both, is shown among the others.</summary>
    internal int OrderOf(int fields) =>
        (fields & Coded) switch
        {
            Top => _orders[0],
            Bottom => _orders[1],
            _ => Math.Min(_orders[0], _orders[1]),
        };

    internal void SetOrders(int fields, int top, int bottom)
    {
        if ((fields & Top) != 0)
            _orders[0] = top;
        if ((fields & Bottom) != 0)
            _orders[1] = bottom;
    }

    /// <summary>Makes the times those of a frame with which counting begins anew.</summary>
    internal void RestartOrders()
    {
        int first = OrderOf(Coded);
        (_orders[0], _orders[1]) = (_orders[0] - first, _orders[1] - first);
    }
}

/// <summary>A picture that others are made from: a frame, or one of its fields.</summary>
internal readonly record struct H264Reference(H264Frame Frame, int Fields)
{
    internal int Order => Frame.OrderOf(Fields);

    internal bool IsLongTerm => (Frame.LongTerm & Fields) == Fields;

    /// <summary>A number that no other picture has.</summary>
    internal int Id => Frame.Id * 4 + Fields;

    /// <summary>The field of the frame that has the parity, for macroblocks of fields.</summary>
    internal H264Reference FieldOf(int fields) => this with { Fields = fields };
}
