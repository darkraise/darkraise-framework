using System.Text;
using Darkraise.Imaging;

namespace Darkraise.Documents.Office.Spreadsheet;

/// <summary>
/// A sheet of a workbook. <see cref="ReadRows"/> reads the rows one by one; asking for a cell reads the whole sheet into memory.
/// </summary>
public sealed class Worksheet
{
    // Many cells can name the same long text, and few cells can be far apart.
    private const int MaxText = 1 << 28;

    private readonly SheetReader? _reader;
    private readonly List<CellRange> _merged = [];
    private readonly List<SheetLink> _links = [];
    private readonly List<SheetNote> _notes = [];
    private readonly SortedDictionary<int, double> _widths = [];
    private readonly WorkbookContext? _context;
    private SortedDictionary<int, SortedDictionary<int, SheetCell>>? _cells;
    private HashSet<int> _hidden = [];
    private bool _hasExtras;

    /// <summary>Makes an empty sheet.</summary>
    /// <param name="name">Its name.</param>
    public Worksheet(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        Name = name;
        _cells = [];
        _hasExtras = true;
    }

    internal Worksheet(string name, WorkbookContext context, string path)
    {
        Name = name;
        _context = context;
        _reader = new SheetReader(context, path);
    }

    /// <summary>The name.</summary>
    public string Name { get; set; }

    /// <summary>Whether it is shown.</summary>
    public SheetVisibility Visibility { get; set; }

    /// <summary>The cells that are shown as one.</summary>
    /// <inheritdoc cref="ReadRows" path="/exception"/>
    public IList<CellRange> MergedRanges => Extras()._merged;

    /// <summary>The links on cells.</summary>
    /// <inheritdoc cref="ReadRows" path="/exception"/>
    public IList<SheetLink> Links => Extras()._links;

    /// <summary>The notes on cells.</summary>
    /// <inheritdoc cref="ReadRows" path="/exception"/>
    public IList<SheetNote> Notes => Extras()._notes;

    /// <summary>The widths of columns in digits of the usual font, by their numbers from 1.</summary>
    /// <inheritdoc cref="ReadRows" path="/exception"/>
    public IDictionary<int, double> ColumnWidths => Extras()._widths;

    /// <summary>A cell, which is made if it is not there.</summary>
    /// <param name="address">Its address, for example <c>B3</c>.</param>
    /// <exception cref="FormatException">It is no address of a cell.</exception>
    /// <inheritdoc cref="ReadRows" path="/exception"/>
    public SheetCell this[string address] => CellAt(CellAddress.Parse(address));

    /// <summary>A cell, which is made if it is not there.</summary>
    /// <param name="row">Its row, from 1.</param>
    /// <param name="column">Its column, from 1.</param>
    /// <exception cref="ArgumentOutOfRangeException">A sheet has no such cell.</exception>
    /// <inheritdoc cref="ReadRows" path="/exception"/>
    public SheetCell this[int row, int column] => CellAt(new CellAddress(row, column));

    /// <summary>
    /// Goes through the rows that have cells with something in them. Until a cell was asked for, they are read from the file as
    /// they are needed, so that a large sheet takes little memory.
    /// </summary>
    /// <returns>The rows from the top.</returns>
    /// <exception cref="ObjectDisposedException">The workbook was disposed.</exception>
    /// <exception cref="FileFormatException">The sheet is damaged, or over a limit.</exception>
    public IEnumerable<SheetRow> ReadRows() =>
        _cells is null
            ? _reader!.ReadRows().Where(row => row.Cells.Count > 0)
            : _cells
                .Select(row => new SheetRow(
                    row.Key,
                    [.. row.Value.Values.Where(cell => !cell.IsEmpty)],
                    _hidden.Contains(row.Key)
                ))
                .Where(row => row.Cells.Count > 0);

    /// <summary>The cells as they are shown: a line for each row, with tabs between the columns.</summary>
    /// <returns>The text; its lines end with <c>\n</c>.</returns>
    /// <exception cref="ImageLimitExceededException">The text would have more than 268 million characters.</exception>
    /// <inheritdoc cref="ReadRows" path="/exception"/>
    public string GetText()
    {
        var text = new StringBuilder();
        int next = 1;
        foreach (SheetRow row in ReadRows())
        {
            for (; next < row.Index; next++)
                text.Append('\n');
            int column = 1;
            foreach (SheetCell cell in row.Cells)
            {
                for (; column < cell.Address.Column; column++)
                    text.Append('\t');
                string value = cell.Text;
                if (text.Length + value.Length > MaxText)
                    throw new ImageLimitExceededException("The text of the sheet is too long.");
                text.Append(value.Replace('\t', ' ').ReplaceLineEndings(" "));
            }

            text.Append('\n');
            next = Math.Max(next, row.Index + 1);
        }

        return text.ToString();
    }

    private Worksheet Extras()
    {
        if (!_hasExtras)
        {
            _hasExtras = true;
            _reader!.ReadExtras(this);
        }

        return this;
    }

    private SheetCell CellAt(CellAddress address)
    {
        if (_cells is null)
        {
            var cells = new SortedDictionary<int, SortedDictionary<int, SheetCell>>();
            var hidden = new HashSet<int>();
            foreach (SheetRow row in _reader!.ReadRows())
            {
                _context!.Package.Count(row.Cells.Count + 1);
                if (row.IsHidden)
                    hidden.Add(row.Index);
                if (!cells.TryGetValue(row.Index, out SortedDictionary<int, SheetCell>? columns))
                    cells[row.Index] = columns = [];
                foreach (SheetCell cell in row.Cells)
                    columns[cell.Address.Column] = cell;
            }

            (_cells, _hidden) = (cells, hidden);
        }

        if (!_cells.TryGetValue(address.Row, out SortedDictionary<int, SheetCell>? line))
        {
            var first = new SheetCell(address) { Uses1904 = _context?.Uses1904 ?? false };
            _cells[address.Row] = new SortedDictionary<int, SheetCell> { [address.Column] = first };
            return first;
        }

        if (!line.TryGetValue(address.Column, out SheetCell? found))
            line[address.Column] = found = new SheetCell(address) { Uses1904 = _context?.Uses1904 ?? false };
        return found;
    }
}
