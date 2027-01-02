namespace Darkraise.Inference.Compute;

/// <summary>
/// One operator. <see cref="GraphBuilder"/> has checked every operand. A backend refuses a node that it does not know.
/// </summary>
internal abstract record GraphNode
{
    /// <summary>What the node is in the model, for messages and measurements.</summary>
    internal required string Name { get; init; }

    /// <summary>What the node makes; null for <see cref="StoreRows"/>.</summary>
    internal GraphValue? Result { get; init; }

    /// <summary>Everything that the node reads.</summary>
    internal abstract IReadOnlyList<GraphValue> Operands { get; }

    /// <summary>The state that the node writes, which is one of its operands; null for most nodes. Later nodes see the change.</summary>
    internal virtual GraphValue? Written => null;
}

internal enum Activation
{
    None,
    Relu,

    /// <summary><c>x / (1 + exp(-x))</c>, which is also called silu.</summary>
    Swish,

    /// <summary>The exact form, <c>x</c> times the normal distribution's integral up to <c>x</c>.</summary>
    Gelu,

    /// <summary>What comes near to it, <c>x / 2 * (1 + tanh(sqrt(2 / pi) * (x + 0.044715 * x³)))</c>.</summary>
    GeluTanh,

    /// <summary><c>1 / (1 + exp(-x))</c>, which opens a gate by a part.</summary>
    Sigmoid,
}

/// <summary>Rows of a weight or a constant, as F32 and times a factor. The row -1 is zeros.</summary>
internal sealed record GetRows(GraphValue Weight, GraphValue Ids, float Scale) : GraphNode
{
    internal override IReadOnlyList<GraphValue> Operands => [Weight, Ids];
}

/// <summary><c>activation(x * weightᵀ + bias)</c>: <c>[rows, in]</c> by <c>[out, in]</c> gives <c>[rows, out]</c>.</summary>
internal sealed record Product(GraphValue X, GraphValue Weight, GraphValue? Bias, Activation Activation) : GraphNode
{
    internal override IReadOnlyList<GraphValue> Operands => Bias is null ? [X, Weight] : [X, Weight, Bias];
}

/// <summary>
/// The layer norm of <c>x + y</c>: each row less its mean, divided by the root of its variance plus epsilon, times gamma, plus
/// beta.
/// </summary>
internal sealed record AddNormalize(GraphValue X, GraphValue Y, GraphValue Gamma, GraphValue Beta, float Epsilon) : GraphNode
{
    internal override IReadOnlyList<GraphValue> Operands => [X, Y, Gamma, Beta];
}

/// <summary>
/// The root mean square norm: each <paramref name="Width"/> neighbouring columns are divided by the root of the mean of their
/// squares plus epsilon and multiplied with the weight. A width below that of the row is the norm of each head.
/// </summary>
internal sealed record Normalize(GraphValue X, GraphValue Weight, float Epsilon, int Width) : GraphNode
{
    internal override IReadOnlyList<GraphValue> Operands => [X, Weight];
}

internal sealed record Add(GraphValue A, GraphValue B) : GraphNode
{
    internal override IReadOnlyList<GraphValue> Operands => [A, B];
}

/// <summary>The products of the numbers of two values, such as those of a gate and what it lets through.</summary>
internal sealed record Multiply(GraphValue A, GraphValue B) : GraphNode
{
    internal override IReadOnlyList<GraphValue> Operands => [A, B];
}

internal enum UnaryKind
{
    /// <inheritdoc cref="Activation.Swish"/>
    Swish,

    /// <inheritdoc cref="Activation.Gelu"/>
    Gelu,

    /// <summary>The hyperbolic tangent.</summary>
    Tanh,

    /// <inheritdoc cref="Activation.GeluTanh"/>
    GeluTanh,

    /// <inheritdoc cref="Activation.Sigmoid"/>
    Sigmoid,
}

/// <summary>A function of each number.</summary>
internal sealed record Unary(GraphValue X, UnaryKind Kind) : GraphNode
{
    internal override IReadOnlyList<GraphValue> Operands => [X];
}

/// <summary>
/// Rotary positions: in each head the columns <c>i</c> and <c>i + turnedWidth / 2</c> are a point that is turned by the position of
/// the row times <c>frequencies[i]</c>. What is behind the turned columns stays as it is.
/// </summary>
/// <param name="X">The rows of queries or keys.</param>
/// <param name="Positions">The position of each row.</param>
/// <param name="Frequencies">One number for each pair of columns; 0 leaves a pair as it is.</param>
/// <param name="HeadWidth">The columns of one head.</param>
/// <param name="TurnedWidth">The first columns of each head, which are turned; all of them for most models.</param>
/// <param name="Magnitude">What the turned points are multiplied with; 1 for most models.</param>
internal sealed record Rotate(
    GraphValue X,
    GraphValue Positions,
    GraphValue Frequencies,
    int HeadWidth,
    int TurnedWidth,
    float Magnitude
) : GraphNode
{
    internal override IReadOnlyList<GraphValue> Operands => [X, Positions, Frequencies];
}

/// <summary>Some neighbouring columns, such as the queries of a product that also made keys and values.</summary>
internal sealed record Slice(GraphValue X, int Start, int Columns) : GraphNode
{
    internal override IReadOnlyList<GraphValue> Operands => [X];
}

/// <summary>The rows that the indexes name, such as those whose logits are wanted.</summary>
internal sealed record SelectRows(GraphValue X, GraphValue Indexes) : GraphNode
{
    internal override IReadOnlyList<GraphValue> Operands => [X, Indexes];
}

/// <summary>
/// What the choice of the next token needs of each row, so that the host need not read all of it: the first numbers as they are,
/// the largest of the others from the top down, the logarithm of the sum of <c>e^x</c> of all that are left (negative infinity
/// when nothing is), and the columns of the largest ones. Of equal numbers the one of the lower column comes first. Only a
/// backend with <see cref="IComputeBackend.SelectsLargest"/> knows it.
/// </summary>
/// <param name="X">The rows.</param>
/// <param name="Kept">The columns at the start that are given as they are.</param>
/// <param name="Count">How many of the other numbers are given.</param>
internal sealed record SelectLargest(GraphValue X, int Kept, int Count) : GraphNode
{
    internal override IReadOnlyList<GraphValue> Operands => [X];
}

/// <summary>
/// Writes each row into the row of the state that <paramref name="Targets"/> names, no two into the same. Nodes after it see the
/// change.
/// </summary>
internal sealed record StoreRows(GraphValue State, GraphValue X, GraphValue Targets) : GraphNode
{
    internal override IReadOnlyList<GraphValue> Operands => [State, X, Targets];

    internal override GraphValue? Written => State;
}

/// <summary>
/// A convolution over the rows of each text, for each column alone: <c>y[t, c] = Σ weight[c, j] * x[t - K + 1 + j, c]</c> with
/// the <c>K</c> columns of the weight. The <c>K - 1</c> rows before a run of rows are in its cell, and the last ones up to its end
/// go to another.
/// </summary>
/// <param name="X">The rows of some texts.</param>
/// <param name="Weight">F32, <c>[columns of x, K]</c>; the last column is for the row itself.</param>
/// <param name="State">F32; a row is a cell with the <c>K - 1</c> rows of a text, the oldest first.</param>
/// <param name="Runs">
/// For each text four numbers: its first row, how many follow each other from there, the cell to read, or -1 for zeros, and the cell
/// to write. The runs follow each other and have all rows of <paramref name="X"/>. No cell is written twice, or read and written.
/// </param>
internal sealed record Convolve(GraphValue X, GraphValue Weight, GraphValue State, GraphValue Runs) : GraphNode
{
    internal override IReadOnlyList<GraphValue> Operands => [X, Weight, State, Runs];

    internal override GraphValue? Written => State;
}

/// <summary>Which head of the keys a head of the values belongs to, where there are more of these.</summary>
internal enum HeadSharing
{
    /// <summary>Value heads side by side share one: <c>h / (valueHeads / keyHeads)</c>.</summary>
    Neighbours,

    /// <summary>The key heads come again and again: <c>h % keyHeads</c>.</summary>
    Alternating,
}

/// <summary>
/// The gated delta rule. Each value head keeps a matrix <c>S</c> for a text, with a row for each column of a key and a column for
/// each column of a value. Row after row it forgets, learns what it did not predict, and answers the query:
/// <c>S *= exp(rate * softplus(decay))</c>, <c>S += k (write * (v - Sᵀk))ᵀ</c>, <c>y = Sᵀq</c>.
/// </summary>
/// <param name="Q">The queries, <c>[rows, keyHeads * width]</c>.</param>
/// <param name="K">The keys, of the same size.</param>
/// <param name="V">The values, <c>[rows, valueHeads * width]</c>.</param>
/// <param name="Write">For each row and value head how much is learned.</param>
/// <param name="Decay">For each row and value head how much is forgotten, before the softplus.</param>
/// <param name="Rates">One number for each value head, below zero for one that forgets.</param>
/// <param name="State">
/// F32; a row is a cell with the matrices of a text, <c>valueHeads * width²</c> numbers. Their order is a matter of the backend.
/// </param>
/// <param name="Runs">As those of <see cref="Convolve"/>.</param>
/// <param name="KeyHeads">The heads of the queries and keys.</param>
/// <param name="ValueHeads">The heads of the values, a multiple of the others.</param>
/// <param name="Width">The columns of one head.</param>
/// <param name="Sharing">Which value heads have the same key head.</param>
internal sealed record DeltaRule(
    GraphValue Q,
    GraphValue K,
    GraphValue V,
    GraphValue Write,
    GraphValue Decay,
    GraphValue Rates,
    GraphValue State,
    GraphValue Runs,
    int KeyHeads,
    int ValueHeads,
    int Width,
    HeadSharing Sharing
) : GraphNode
{
    internal override IReadOnlyList<GraphValue> Operands => [Q, K, V, Write, Decay, Rates, State, Runs];

    internal override GraphValue? Written => State;
}

/// <summary>
/// Attention of each query row over its own range of key rows: the softmax of <c>scale * q · key</c> weighs the values, for each
/// head alone.
/// </summary>
/// <param name="Q">The queries, <c>[rows, heads * headWidth]</c>.</param>
/// <param name="Keys">
/// The key rows, <c>[any, keyValueHeads * headWidth]</c>: a state, or a result of the same run.
/// </param>
/// <param name="Values">The value rows, beside the keys and of the same size.</param>
/// <param name="Ranges">
/// For each query row <c>first</c> and <c>count</c>, at least one. Key <c>j</c> of the row is the key row <c>first + j</c>, or
/// <c>table[first + j]</c> when there is a table.
/// </param>
/// <param name="Table">Numbers of key rows; null for none.</param>
/// <param name="Origins">
/// For each query row the key row at which its text begins, which is not behind its first one; null when the rows of a text begin
/// at the same key. Rows of a window that moves through a text need it: a backend that adds the keys in parts counts them from
/// there, so that rows share what they read and a text has the same bits wherever it lies. There is none beside a table.
/// </param>
/// <param name="Heads">The heads of the queries.</param>
/// <param name="KeyValueHeads">
/// The heads of the keys and values; each serves as many heads of the queries, side by side, as there are more of those.
/// </param>
/// <param name="HeadWidth">The columns of one head.</param>
/// <param name="Scale">What the products are multiplied with before the softmax.</param>
internal sealed record Attention(
    GraphValue Q,
    GraphValue Keys,
    GraphValue Values,
    GraphValue Ranges,
    GraphValue? Table,
    GraphValue? Origins,
    int Heads,
    int KeyValueHeads,
    int HeadWidth,
    float Scale
) : GraphNode
{
    internal override IReadOnlyList<GraphValue> Operands =>
        (Table ?? Origins) is { } last ? [Q, Keys, Values, Ranges, last] : [Q, Keys, Values, Ranges];
}
