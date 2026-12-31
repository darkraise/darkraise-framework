using Darkraise.Scripting.Compiling;

namespace Darkraise.Scripting.Runtime.Trees;

/// <summary>
/// The blocks of a hot function, each made from its instructions when the function first gets there. Between two blocks
/// everything is where the instructions would have it, in the frame's slots, so the interpreter can go on at any block's
/// place and a block at any instruction.
/// </summary>
internal sealed class FunctionTree(FunctionTemplate template)
{
    private const int MaxInstructions = 96;
    private const int FewInstructions = 4;

    private readonly Dictionary<(int Pc, int Depth), Block> _blocks = [];

    // Blocks share no code, so a place many of them lead over is made many times: past this many instructions in all,
    // the blocks still to come are short.
    private int _instructionsLeft = 256 + 2 * template.Code.Length;

    // The block of a function that is one alone.
    public Block? Whole { get; private set; }

    public Edge Start => field ??= new Edge(this, 0, template.RegisterCount);

    public Block At(int pc, int depth)
    {
        if (_blocks.TryGetValue((pc, depth), out Block? block))
            return block;
        var builder = new BlockBuilder(this, template, pc, depth);
        block = builder.Build(_instructionsLeft > 0 ? MaxInstructions : FewInstructions);
        if (template.Source.Made is { } made)
            made.Bytes += (long)builder.Instructions * BlockBuilder.NodeBytes;
        _instructionsLeft -= builder.Instructions;
        _blocks.Add((pc, depth), block);
        if (pc == 0 && template.IsPlain && block.IsWhole && !builder.HasHandlers)
            Whole = block;
        return block;
    }
}
