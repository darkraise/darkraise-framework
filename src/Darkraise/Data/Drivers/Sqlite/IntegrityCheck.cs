using System.Buffers.Binary;
using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using Darkraise.Data.Drivers.Sqlite.BTree;
using Darkraise.Data.Drivers.Sqlite.Pager;
using Darkraise.Data.Drivers.Sqlite.Records;

namespace Darkraise.Data.Drivers.Sqlite;

// The engine's PRAGMA integrity_check (D10): every page used exactly once (by a tree, an overflow chain, the freelist or,
// in an auto-vacuum file, the pointer map) except the lock-byte page, which must be unused; every tree page well formed,
// its cells, freeblocks and fragments covering its content area exactly; leaves at one depth; rowids in order within
// their parents' keys; every record parsed; index entries in order when the index's shape is given.
[Experimental("DRDATA001")]
internal static class IntegrityCheck
{
    public const int MaxProblems = 100;

    public static async ValueTask<IntegrityReport> RunAsync(
        IPageSource store,
        IReadOnlyDictionary<string, IndexShape> shapes,
        CancellationToken cancellationToken
    )
    {
        if (store.PageCount == 0)
            return new IntegrityReport([], []);
        DatabaseHeader header = DatabaseHeader.Parse(await store.GetPageAsync(1, cancellationToken).ConfigureAwait(false));
        var run = new Run(store, header, shapes);
        await run.ExecuteAsync(cancellationToken).ConfigureAwait(false);
        return new IntegrityReport(run.Problems, run.Unchecked);
    }

    private sealed class Run(IPageSource store, DatabaseHeader header, IReadOnlyDictionary<string, IndexShape> shapes)
    {
        private readonly BitArray _used = new(checked((int)store.PageCount + 1));
        private readonly int _usable = store.UsableSize;

        public List<string> Problems { get; } = [];

        public List<string> Unchecked { get; } = [];

        public async ValueTask ExecuteAsync(CancellationToken cancellationToken)
        {
            if (header.IsAutoVacuum)
            {
                for (uint page = 2; page <= store.PageCount; page++)
                {
                    if (PointerMapPageOf(page) == page)
                        Mark(page, "the pointer map");
                }
            }
            await CheckFreelistAsync(cancellationToken).ConfigureAwait(false);
            List<(string Name, uint Root)> trees = await ReadSchemaAsync(cancellationToken).ConfigureAwait(false);
            await CheckTreeAsync("sqlite_schema", 1, cancellationToken).ConfigureAwait(false);
            foreach ((string name, uint root) in trees)
                await CheckTreeAsync(name, root, cancellationToken).ConfigureAwait(false);
            for (uint page = 1; page <= store.PageCount && Problems.Count < MaxProblems; page++)
            {
                if (!_used[(int)page] && page != store.LockBytePage)
                    Problem($"page {page} is never used");
            }
        }

        private uint PointerMapPageOf(uint page)
        {
            uint perMap = (uint)(_usable / 5) + 1;
            uint result = (page - 2) / perMap * perMap + 2;
            return result == store.LockBytePage ? result + 1 : result;
        }

        private async ValueTask CheckFreelistAsync(CancellationToken cancellationToken)
        {
            uint trunk = header.FirstFreelistTrunk;
            long count = 0;
            int maxLeaves = _usable / 4 - 2;
            while (trunk != 0 && Mark(trunk, "the freelist"))
            {
                byte[] data = await store.GetPageAsync(trunk, cancellationToken).ConfigureAwait(false);
                uint leaves = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(4));
                if (leaves > maxLeaves)
                {
                    Problem($"freelist trunk page {trunk} holds too many leaves");
                    return;
                }
                for (int i = 0; i < leaves; i++)
                    Mark(BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(8 + 4 * i)), "the freelist");
                count += 1 + leaves;
                trunk = BinaryPrimitives.ReadUInt32BigEndian(data);
            }
            if (count != header.FreelistCount)
                Problem($"the freelist holds {count} pages but the header says {header.FreelistCount}");
        }

        private async ValueTask<List<(string Name, uint Root)>> ReadSchemaAsync(CancellationToken cancellationToken)
        {
            var trees = new List<(string, uint)>();
            try
            {
                BTreeCursor cursor = await BTreeCursor.OpenAsync(store, 1, cancellationToken).ConfigureAwait(false);
                if (!cursor.IsTable)
                {
                    Problem("sqlite_schema is not a table tree");
                    return trees;
                }
                for (bool more = await cursor.FirstAsync(cancellationToken).ConfigureAwait(false); more; )
                {
                    RecordView row = await cursor.ReadRecordAsync(cancellationToken).ConfigureAwait(false);
                    if (row.Count < 5 || row.Kind(1) != SqliteValueKind.Text)
                        Problem($"sqlite_schema row {cursor.Rowid} is malformed");
                    else if (row.Kind(3) == SqliteValueKind.Integer && row.GetInt64(3) != 0)
                    {
                        long root = row.GetInt64(3);
                        if (root < 1 || root > uint.MaxValue)
                            Problem($"sqlite_schema row {cursor.Rowid} names an invalid root page");
                        else
                            trees.Add((Decode(row.Bytes(1)), (uint)root));
                    }
                    more = await cursor.NextAsync(cancellationToken).ConfigureAwait(false);
                }
            }
            catch (DatabaseProtocolException e)
            {
                Problem("sqlite_schema: " + e.Message);
            }
            return trees;
        }

        private string Decode(ReadOnlySpan<byte> text) =>
            header.TextEncoding switch
            {
                SqliteTextEncoding.Utf16Le => Encoding.Unicode.GetString(text),
                SqliteTextEncoding.Utf16Be => Encoding.BigEndianUnicode.GetString(text),
                _ => Encoding.UTF8.GetString(text),
            };

        private async ValueTask CheckTreeAsync(string name, uint root, CancellationToken cancellationToken)
        {
            var tree = new Tree(name);
            try
            {
                await CheckPageAsync(tree, root, 0, long.MinValue, long.MaxValue, cancellationToken).ConfigureAwait(false);
            }
            catch (DatabaseProtocolException e)
            {
                Problem($"{name}: {e.Message}");
            }
            if (tree.IsIndex && tree.Shape is null)
                Unchecked.Add(name);
        }

        // Rowids under this page lie in (min, max]; min is exclusive except at long.MinValue, the whole range.
        private async ValueTask CheckPageAsync(
            Tree tree,
            uint number,
            int depth,
            long min,
            long max,
            CancellationToken cancellationToken
        )
        {
            if (depth >= BTreeCursor.MaxDepth)
            {
                Problem($"{tree.Name}: the tree is deeper than {BTreeCursor.MaxDepth} levels");
                return;
            }
            if (!Mark(number, tree.Name))
                return;
            byte[] data = await store.GetPageAsync(number, cancellationToken).ConfigureAwait(false);
            BTreePage page = BTreePage.Parse(number, data, _usable);
            if (depth == 0)
            {
                tree.IsIndex = !page.IsTable;
                tree.Shape = tree.IsIndex && shapes.TryGetValue(tree.Name, out IndexShape? shape) ? shape : null;
            }
            else if (page.IsTable == tree.IsIndex)
            {
                Problem($"{tree.Name}: page {number} mixes table and index pages");
                return;
            }
            else if (page.CellCount == 0)
            {
                Problem($"{tree.Name}: page {number} holds no cell");
            }
            CheckSpace(tree, page);
            int count = page.CellCount;
            long lower = min;
            for (int i = 0; i < count; i++)
            {
                Cell cell = page.ReadCell(i);
                // A record is read only over a chain this check has just claimed, so a chain shared by many cells is
                // read once and the check's reads stay within the file's size.
                bool chainSound = await CheckOverflowAsync(tree, cell, cancellationToken).ConfigureAwait(false);
                if (page.IsTable)
                {
                    bool inRange = (lower == long.MinValue || cell.Rowid > lower) && cell.Rowid <= max;
                    if (!inRange || (i > 0 && cell.Rowid <= lower))
                        Problem($"{tree.Name}: rowid {cell.Rowid} on page {number} is out of order");
                    if (page.IsLeaf && chainSound)
                        await CheckRecordAsync(tree, page, cell, cancellationToken).ConfigureAwait(false);
                    else
                        await CheckPageAsync(tree, cell.LeftChild, depth + 1, lower, cell.Rowid, cancellationToken)
                            .ConfigureAwait(false);
                    lower = cell.Rowid;
                }
                else
                {
                    if (!page.IsLeaf)
                        await CheckPageAsync(tree, cell.LeftChild, depth + 1, min, max, cancellationToken).ConfigureAwait(false);
                    if (chainSound)
                        await CheckRecordAsync(tree, page, cell, cancellationToken).ConfigureAwait(false);
                }
            }
            if (page.IsLeaf)
            {
                if (tree.LeafDepth < 0)
                    tree.LeafDepth = depth;
                else if (tree.LeafDepth != depth)
                    Problem($"{tree.Name}: leaf page {number} is at another depth than the tree's other leaves");
                return;
            }
            await CheckPageAsync(tree, page.RightChild, depth + 1, page.IsTable ? lower : min, max, cancellationToken)
                .ConfigureAwait(false);
        }

        private async ValueTask CheckRecordAsync(Tree tree, BTreePage page, Cell cell, CancellationToken cancellationToken)
        {
            RecordView record;
            try
            {
                byte[] payload = await Payload.ReadAsync(store, page, cell, cancellationToken).ConfigureAwait(false);
                record = RecordView.Parse(payload, store.Limits);
            }
            catch (DatabaseProtocolException e)
            {
                Problem($"{tree.Name}: a record on page {page.Number}: {e.Message}");
                return;
            }
            if (tree.IsIndex && tree.Shape is { } shape)
            {
                if (tree.Previous is { } previous)
                {
                    int order = RecordComparer.Compare(previous, record, shape, header.TextEncoding);
                    if (order > 0 || order == 0 && previous.Count >= record.Count)
                        Problem($"{tree.Name}: an entry on page {page.Number} is out of order");
                }
                tree.Previous = record;
            }
        }

        private async ValueTask<bool> CheckOverflowAsync(Tree tree, Cell cell, CancellationToken cancellationToken)
        {
            long expected = Payload.OverflowPages(cell, _usable);
            uint next = cell.OverflowPage;
            for (long i = 0; i < expected; i++)
            {
                if (next == 0)
                {
                    Problem($"{tree.Name}: {expected - i} of {expected} pages are missing from an overflow chain");
                    return false;
                }
                if (!Mark(next, tree.Name + "'s overflow"))
                    return false;
                byte[] data = await store.GetPageAsync(next, cancellationToken).ConfigureAwait(false);
                next = BinaryPrimitives.ReadUInt32BigEndian(data);
            }
            return true;
        }

        // The content area [content start, usable size) is covered by cells, freeblocks and the fragments the header
        // counts, each byte once.
        private void CheckSpace(Tree tree, BTreePage page)
        {
            int start = page.CellContentStart;
            if (start < page.CellPointerEnd || start > _usable)
            {
                Problem($"{tree.Name}: page {page.Number}'s content area is invalid");
                return;
            }
            var ranges = new List<(int Start, int End)>(page.CellCount + 4);
            for (int i = 0; i < page.CellCount; i++)
            {
                int offset = page.CellOffset(i);
                if (offset < start)
                {
                    Problem($"{tree.Name}: a cell on page {page.Number} lies outside the content area");
                    return;
                }
                ranges.Add((offset, offset + Math.Max(page.ReadCell(i).Size, 4)));
            }
            int position = page.FirstFreeblock;
            for (int blocks = 0; position != 0; blocks++)
            {
                if (blocks > _usable / 4 || position < start || position > _usable - 4)
                {
                    Problem($"{tree.Name}: page {page.Number}'s freeblock list is invalid");
                    return;
                }
                int size = BinaryPrimitives.ReadUInt16BigEndian(page.Data.AsSpan(position + 2));
                int next = BinaryPrimitives.ReadUInt16BigEndian(page.Data.AsSpan(position));
                if (size < 4 || position + size > _usable || next != 0 && next <= position + size + 3)
                {
                    Problem($"{tree.Name}: page {page.Number}'s freeblock list is invalid");
                    return;
                }
                ranges.Add((position, position + size));
                position = next;
            }
            ranges.Sort();
            int covered = start;
            int fragments = 0;
            foreach ((int from, int to) in ranges)
            {
                if (from < covered || to > _usable)
                {
                    Problem($"{tree.Name}: bytes of page {page.Number} are used twice");
                    return;
                }
                fragments += from - covered;
                covered = to;
            }
            fragments += _usable - covered;
            if (fragments != page.FragmentedBytes)
                Problem($"{tree.Name}: page {page.Number} has {fragments} fragmented bytes but says {page.FragmentedBytes}");
        }

        private bool Mark(uint page, string user)
        {
            if (page < 1 || page > store.PageCount)
            {
                Problem($"{user}: page {page} is past the end of the file");
                return false;
            }
            if (page == store.LockBytePage)
            {
                Problem($"{user}: the lock-byte page {page} is used");
                return false;
            }
            if (_used[(int)page])
            {
                Problem($"{user}: page {page} is used twice");
                return false;
            }
            _used[(int)page] = true;
            return true;
        }

        private void Problem(string text)
        {
            if (Problems.Count < MaxProblems)
                Problems.Add(text);
        }
    }

    private sealed class Tree(string name)
    {
        public string Name { get; } = name;

        public bool IsIndex { get; set; }

        public IndexShape? Shape { get; set; }

        public int LeafDepth { get; set; } = -1;

        public RecordView? Previous { get; set; }
    }
}
