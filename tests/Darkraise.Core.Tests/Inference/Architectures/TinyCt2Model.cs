using Darkraise.Tests.Inference.Files;

namespace Darkraise.Tests.Inference.Architectures;

/// <summary>A model of one layer on each side in the form of CTranslate2, all of whose weights are ones.</summary>
internal sealed class TinyCt2Model
{
    internal const int Width = 4;
    internal const int Tokens = 7;
    internal const int Positions = 8;

    private readonly Dictionary<string, byte[]> _variables = [];

    internal TinyCt2Model()
    {
        foreach (string stack in new[] { "encoder", "decoder" })
        {
            string layer = stack + "/layer_0/";
            Set(stack + (stack == "encoder" ? "/embeddings_0/weight" : "/embeddings/weight"), Tokens, Width);
            Set(stack + "/position_encodings/encodings", Positions, Width);
            Product(layer + "self_attention/linear_0", 3 * Width, Width);
            Product(layer + "self_attention/linear_1", Width, Width);
            Norm(layer + "self_attention");
            Product(layer + "ffn/linear_0", 6, Width);
            Product(layer + "ffn/linear_1", Width, 6);
            Norm(layer + "ffn");
            SetNumber(stack + "/num_heads", 2);
            SetNumber(stack + "/activation", 0);
            SetNumber(stack + "/pre_norm", 0);
            SetNumber(stack + "/scale_embeddings", 2);
        }

        Product("decoder/layer_0/attention/linear_0", Width, Width);
        Product("decoder/layer_0/attention/linear_1", 2 * Width, Width);
        Product("decoder/layer_0/attention/linear_2", Width, Width);
        Norm("decoder/layer_0/attention");
        Product("decoder/projection", Tokens, Width);
        SetNumber("decoder/start_from_zero_embedding", 1);
        SetNumber("decoder/alignment_layer", -1);
    }

    internal void Set(string name, params int[] shape) =>
        _variables[name] = Ct2File.Variable(
            name,
            Ct2File.F32,
            [.. shape.Select(dimension => (uint)dimension)],
            Ct2File.Floats([.. Enumerable.Repeat(1f, shape.Aggregate(1, (a, b) => a * b))])
        );

    internal void SetNumber(string name, float value) =>
        _variables[name] = Ct2File.Variable(name, Ct2File.F32, [], Ct2File.Floats(value));

    internal void SetFlag(string name, bool value) =>
        _variables[name] = Ct2File.Variable(name, Ct2File.I8, [], Ct2File.Bytes(value ? (sbyte)1 : (sbyte)0));

    internal void Remove(string name) => _variables.Remove(name);

    internal void Write(string folder) => File.WriteAllBytes(Path.Combine(folder, "model.bin"), Write());

    internal byte[] Write() => Ct2File.Write([.. _variables.Values]);

    private void Product(string name, int rows, int columns)
    {
        Set(name + "/weight", rows, columns);
        Set(name + "/bias", rows);
    }

    private void Norm(string name)
    {
        Set(name + "/layer_norm/gamma", Width);
        Set(name + "/layer_norm/beta", Width);
    }
}
