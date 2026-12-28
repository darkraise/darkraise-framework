using System.Runtime.InteropServices;
using Darkraise.Imaging;
using Darkraise.Imaging.Primitives;
using Darkraise.Ocr.Network;

namespace Darkraise.Ocr.Layout;

/// <summary>Finds the pieces of ink that hang together, most of which are letters or parts of them.</summary>
internal static class InkPieces
{
    private const int MaxPieces = 1 << 22;

    /// <summary>Finds the letters of a page, dark ones and light ones on dark paper, and a byte for each pixel of them.</summary>
    internal static (byte[] Ink, List<RectI> Pieces) Find(LineImage page, CancellationToken cancellationToken)
    {
        byte[] ink = InkMap.Create(page, false, cancellationToken),
            light = InkMap.Create(page, true, cancellationToken);
        List<RectI> pieces = Find(ink, page.Width, cancellationToken);
        if (light.AsSpan().IndexOf((byte)1) < 0)
            return (ink, pieces);
        List<RectI> added = Find(light, page.Width, cancellationToken);
        double letter = PageLayout.FindLetterHeight([.. pieces, .. added]);
        // A small dark box with light text is as large as a letter, and has to go for its text to be found.
        var boxes = new HashSet<RectI>();
        var lights = new PieceIndex(added.Where(piece => PageLayout.IsLetter(piece, letter) && !IsBox(piece)), letter);
        foreach (RectI box in pieces.Where(IsAroundText).ToArray())
        {
            for (int y = box.Y; y < box.Bottom; y++)
                ink.AsSpan(y * page.Width + box.X, box.Width).Clear();
            boxes.Add(box);
        }

        pieces.RemoveAll(boxes.Contains);
        var around = new PieceIndex(boxes, letter);

        // The holes in dark letters look like light letters, and so does the paper between and around them.
        var dark = new PieceIndex(pieces.Where(piece => PageLayout.IsLetter(piece, letter)), letter);
        foreach (RectI piece in added)
        {
            if (
                piece.Height > 5 * letter
                || piece.Width > 25 * letter
                || IsBox(piece)
                || dark.AnyIn(Widen(piece))
                || IsBeside(piece)
            )
                continue;
            pieces.Add(piece);
            for (int y = piece.Y; y < piece.Bottom; y++)
                light.AsSpan(y * page.Width + piece.X, piece.Width).CopyTo(ink.AsSpan(y * page.Width + piece.X));
        }

        return (ink, pieces);

        static RectI Widen(RectI piece) =>
            new(Math.Max(piece.X - 2, 0), Math.Max(piece.Y - 2, 0), piece.Width + 4, piece.Height + 4);

        // The paper beside a dark box is no light letter either.
        bool IsBeside(RectI piece) => around.AnyIn(Widen(piece), box => RectI.Intersect(box, piece) != piece);

        bool IsAroundText(RectI piece)
        {
            const int LeastLetters = 2;
            return PageLayout.IsLetter(piece, letter)
                && piece.Width > 1.2 * piece.Height
                && lights.CountIn(piece, LeastLetters) == LeastLetters
                && Filled(ink, piece) > 0.6;
        }

        // The empty cell of a table.
        bool IsBox(RectI piece) => piece.Width >= 0.5 * letter && piece.Height >= 0.5 * letter && Filled(light, piece) > 0.9;

        double Filled(byte[] map, RectI piece)
        {
            long filled = 0;
            for (int y = piece.Y; y < piece.Bottom; y++)
                filled += map.AsSpan(y * page.Width + piece.X, piece.Width).Count((byte)1);
            return (double)filled / Math.BigMul(piece.Width, piece.Height);
        }
    }

    private struct Piece
    {
        internal int Parent;
        internal int Left;
        internal int Top;
        internal int Right;
        internal int Bottom;
    }

    /// <summary>Finds the smallest rectangles around the pieces.</summary>
    internal static List<RectI> Find(ReadOnlySpan<byte> ink, int width, CancellationToken cancellationToken)
    {
        var pieces = new List<Piece>();
        // The stretches of ink in the row above and in this one, and the piece of each.
        List<(int Start, int End, int Piece)> above = [],
            row = [];
        int height = ink.Length / width;
        for (int y = 0; y < height; y++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ReadOnlySpan<byte> pixels = ink.Slice(y * width, width);
            int touching = 0;
            for (int x = 0; x < width; x++)
            {
                int skipped = pixels[x..].IndexOf((byte)1);
                if (skipped < 0)
                    break;
                int start = x + skipped,
                    length = pixels[start..].IndexOf((byte)0);
                x = length < 0 ? width : start + length;
                int piece = -1;
                // Corners touch as well.
                while (touching < above.Count && above[touching].End < start)
                    touching++;
                for (int i = touching; i < above.Count && above[i].Start <= x; i++)
                    piece = piece < 0 ? Root(above[i].Piece) : Join(piece, Root(above[i].Piece));
                if (piece < 0)
                {
                    if (pieces.Count == MaxPieces)
                        throw new ImageLimitExceededException($"The page has more than {MaxPieces} specks.");
                    piece = pieces.Count;
                    pieces.Add(
                        new Piece
                        {
                            Parent = piece,
                            Left = start,
                            Top = y,
                            Right = x,
                            Bottom = y + 1,
                        }
                    );
                }

                ref Piece own = ref CollectionsMarshal.AsSpan(pieces)[piece];
                (own.Left, own.Right, own.Bottom) = (Math.Min(own.Left, start), Math.Max(own.Right, x), y + 1);
                row.Add((start, x, piece));
            }

            (above, row) = (row, above);
            row.Clear();
        }

        var found = new List<RectI>();
        for (int i = 0; i < pieces.Count; i++)
        {
            Piece piece = pieces[i];
            if (piece.Parent == i)
                found.Add(new RectI(piece.Left, piece.Top, piece.Right - piece.Left, piece.Bottom - piece.Top));
        }

        return found;

        int Root(int piece)
        {
            Span<Piece> all = CollectionsMarshal.AsSpan(pieces);
            while (all[piece].Parent != piece)
                piece = all[piece].Parent = all[all[piece].Parent].Parent;
            return piece;
        }

        int Join(int one, int other)
        {
            if (one == other)
                return one;
            if (one > other)
                (one, other) = (other, one);
            Span<Piece> all = CollectionsMarshal.AsSpan(pieces);
            Piece joined = all[other];
            all[other].Parent = one;
            all[one].Left = Math.Min(all[one].Left, joined.Left);
            all[one].Top = Math.Min(all[one].Top, joined.Top);
            all[one].Right = Math.Max(all[one].Right, joined.Right);
            all[one].Bottom = Math.Max(all[one].Bottom, joined.Bottom);
            return one;
        }
    }
}
