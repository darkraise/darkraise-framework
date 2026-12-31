using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging;
using Darkraise.Inference;
using Darkraise.Inference.Compute;
using Darkraise.Inference.Files;

namespace Darkraise.AotTests.Modules;

internal static partial class InferenceChecks
{
    private static void RegisterFiles(List<Check> checks)
    {
        checks.Add(new("Inference/Files", "a CTranslate2 model gives its weights and attributes", Ct2Model));
        checks.Add(new("Inference/Files", "a PyTorch model gives its weights, and nothing in it is run", TorchModel));
        checks.Add(new("Inference/Files", "a GGUF model in two parts gives its weights and metadata", GgufModel));
        checks.Add(
            new("Inference/Files", "safetensors files are read by their index, and only from the folder", SafetensorsModel)
        );
    }

    private static void Ct2Model(CheckContext context)
    {
        byte[] model =
        [
            .. Little(6),
            .. Name("TransformerSpec"),
            .. Little(7),
            .. Little(3),
            .. Name("w"),
            2,
            .. Little(2),
            .. Little(3),
            1,
            .. Little(6),
            .. "\u0001\u0002\u0003\u0004\u0005\u0006"u8,
            .. Name("w_scale"),
            1,
            .. Little(2),
            0,
            .. Little(8),
            .. BitConverter.GetBytes(2f),
            .. BitConverter.GetBytes(4f),
            .. Name("num_heads"),
            0,
            2,
            .. Little(2),
            8,
            0,
            .. Little(1),
            .. Name("tied"),
            .. Name("w"),
        ];
        string directory = context.CreateTempDirectory();
        context.WriteFile(directory, "model.bin", model);
        using (ModelFolder folder = ModelFolder.Open(directory, InferenceLimits.Default, CancellationToken.None))
        {
            WeightEntry tied = folder.Weights.Weights["tied"];
            context.Require(
                tied is { Type: TensorType.I8Row, Shape: [2, 3], Length: 6, Scales.Length: 8 },
                $"the weight is {tied}, expected I8Row of 2 rows and 3 columns"
            );
            context.Require(
                folder.Weights.Slice(tied, 3, 3).SequenceEqual("\u0004\u0005\u0006"u8)
                    && BinaryPrimitives.ReadSingleLittleEndian(folder.Weights.Slice(tied.Scales!, 4, 4)) == 4,
                "the second row or its scale is wrong"
            );
            double heads = ((Ct2Container)folder.Weights).Attributes["num_heads"];
            context.Require(heads == 8, $"num_heads is {heads}, expected 8");
        }

        context.WriteFile(directory, "model.bin", model.AsSpan(..^1));
        string? message = null;
        try
        {
            ModelFolder.Open(directory, InferenceLimits.Default, CancellationToken.None).Dispose();
        }
        catch (MalformedFileException e)
        {
            message = e.Message;
        }

        context.Require(message is not null, "a model without its last byte is read");

        static byte[] Little(int value) => BitConverter.GetBytes(value);
        static byte[] Name(string name) => [(byte)(name.Length + 1), 0, .. Encoding.ASCII.GetBytes(name), 0];
    }

    private static void TorchModel(CheckContext context)
    {
        // Magic number, version and system; the weights; the keys; one storage of three numbers.
        byte[] start =
        [
            .. Convert.FromHexString("80028A0A6CFC9C46F9206AA850192E80024DE9032E"),
            0x80,
            2,
            .. "}X"u8,
            .. "\u000D\0\0\0little_endian"u8,
            0x88,
            .. "s."u8,
        ];
        byte[] Model(string function) =>
            [
                .. start,
                0x80,
                2,
                .. Encoding.ASCII.GetBytes("ccollections\nOrderedDict\n)RX\u0004\0\0\0bias" + function),
                .. Encoding.ASCII.GetBytes(
                    "((X\u0007\0\0\0storagectorch\nFloatStorage\nX\u0001\0\0\u00000X\u0003\0\0\0cpuK\u0003NtQ"
                ),
                .. "K\u0001K\u0002"u8,
                0x85,
                .. "K\u0001"u8,
                0x85,
                0x89,
                .. "ccollections\nOrderedDict\n)RtRs."u8,
                0x80,
                2,
                .. "]X\u0001\0\0\u00000a."u8,
                .. BitConverter.GetBytes(3L),
                .. BitConverter.GetBytes(1f),
                .. BitConverter.GetBytes(2f),
                .. BitConverter.GetBytes(3f),
            ];

        string directory = context.CreateTempDirectory();
        context.WriteFile(directory, "pytorch_model.bin", Model("ctorch._utils\n_rebuild_tensor_v2\n"));
        using (ModelFolder folder = ModelFolder.Open(directory, InferenceLimits.Default, CancellationToken.None))
        {
            WeightEntry bias = folder.Weights.Weights["bias"];
            context.Require(
                bias is { Type: TensorType.F32, Shape: [2] }
                    && BinaryPrimitives.ReadSingleLittleEndian(folder.Weights.Slice(bias, 0, 4)) == 2,
                $"the weight is {bias}, expected two numbers that begin with 2"
            );
        }

        context.WriteFile(directory, "pytorch_model.bin", Model("cos\nsystem\n"));
        string? message = null;
        try
        {
            ModelFolder.Open(directory, InferenceLimits.Default, CancellationToken.None).Dispose();
        }
        catch (UnsupportedFormatException e)
        {
            message = e.Message;
        }

        context.Require(
            message?.Contains("'os.system'", StringComparison.Ordinal) == true,
            $"a pickle that names os.system gave: {message ?? "nothing"}"
        );
    }

    private static void GgufModel(CheckContext context)
    {
        byte[] Part(byte number, params byte[][] weights)
        {
            byte[] header =
            [
                .. "GGUF"u8,
                .. BitConverter.GetBytes(3),
                .. BitConverter.GetBytes((long)weights.Length),
                .. BitConverter.GetBytes(5L),
                .. Item("split.no", 2),
                number,
                0,
                .. Item("split.count", 2),
                2,
                0,
                .. Item("split.tensors.count", 5),
                .. BitConverter.GetBytes(2),
                .. Item("general.architecture", 8),
                .. Text("qwen3"),
                .. Item("tokenizer.ggml.tokens", 9),
                .. BitConverter.GetBytes(8),
                .. BitConverter.GetBytes(2L),
                .. Text("a"),
                .. Text("\u0120b"),
                .. weights.SelectMany(weight => weight),
            ];
            return [.. header, .. new byte[(32 - (header.Length % 32)) % 32]];
        }

        string directory = context.CreateTempDirectory();
        // Three columns and two rows of F32; a block of 32 columns of Q8_0.
        context.WriteFile(
            directory,
            "m-00001-of-00002.gguf",
            [
                .. Part(0, [.. Text("w"), .. BitConverter.GetBytes(2), .. Longs(3, 2), .. BitConverter.GetBytes(0), .. Longs(0)]),
                .. new[] { 1f, 2, 3, 4, 5, 6 }.SelectMany(BitConverter.GetBytes),
            ]
        );
        string second = context.WriteFile(
            directory,
            "m-00002-of-00002.gguf",
            [
                .. Part(1, [.. Text("q"), .. BitConverter.GetBytes(1), .. Longs(32), .. BitConverter.GetBytes(8), .. Longs(0)]),
                .. Enumerable.Range(0, 34).Select(i => (byte)i),
            ]
        );
        using (ModelFolder folder = ModelFolder.Open(second, InferenceLimits.Default, CancellationToken.None))
        {
            GgufContainer container = (GgufContainer)folder.Weights;
            WeightEntry w = container.Weights["w"],
                q = container.Weights["q"];
            context.Require(
                w is { Type: TensorType.F32, Shape: [2, 3], Length: 24 }
                    && q is { Type: TensorType.Q8_0, Shape: [32], Length: 34 },
                $"the weights are {w} and {q}, expected F32 of 2 rows and 3 columns, and one block of Q8_0"
            );
            context.Require(
                BinaryPrimitives.ReadSingleLittleEndian(container.Slice(w, 20, 4)) == 6 && container.Slice(q, 33, 1)[0] == 33,
                "the last number of a weight is wrong"
            );
            string[]? tokens = container.Metadata.Texts("tokenizer.ggml.tokens", 2, CancellationToken.None);
            context.Require(
                container.Metadata.Text("general.architecture") == "qwen3" && tokens is ["a", "\u0120b"],
                $"the metadata has the tokens {string.Join(' ', tokens ?? [])}"
            );
        }

        context.WriteFile(directory, "m-00001-of-00002.gguf", Part(0));
        RequireRefused<MalformedFileException>(context, directory, "weights together");

        static byte[] Text(string text) =>
            [.. BitConverter.GetBytes((long)Encoding.UTF8.GetByteCount(text)), .. Encoding.UTF8.GetBytes(text)];
        static byte[] Item(string key, int type) => [.. Text(key), .. BitConverter.GetBytes(type)];
        static byte[] Longs(params long[] values) => [.. values.SelectMany(BitConverter.GetBytes)];
    }

    private static void SafetensorsModel(CheckContext context)
    {
        string directory = context.CreateTempDirectory();
        context.WriteFile(
            directory,
            "a.safetensors",
            File(
                """{"__metadata__":{"format":"pt"},"ids":{"dtype":"I64","shape":[1],"data_offsets":[8,16]},"w":{"dtype":"F32","shape":[2,1],"data_offsets":[0,8]}}""",
                [0, 0, 128, 63, 0, 0, 0, 64, 1, 0, 0, 0, 0, 0, 0, 0]
            )
        );
        context.WriteFile(
            directory,
            "b.safetensors",
            File("""{"b":{"dtype":"BF16","shape":[1],"data_offsets":[0,2]}}""", [128, 63])
        );
        context.WriteFile(
            directory,
            "model.safetensors.index.json",
            """{"metadata":{},"weight_map":{"ids":"a.safetensors","w":"a.safetensors","b":"b.safetensors"}}"""u8
        );
        using (ModelFolder folder = ModelFolder.Open(directory, InferenceLimits.Default, CancellationToken.None))
        {
            IReadOnlyDictionary<string, WeightEntry> weights = folder.Weights.Weights;
            context.Require(
                weights.Count == 2
                    && weights["w"] is { Type: TensorType.F32, Shape: [2, 1] }
                    && weights["b"] is { Type: TensorType.BF16, Shape: [1] },
                $"the weights are {string.Join(", ", weights)}"
            );
            context.Require(
                BinaryPrimitives.ReadSingleLittleEndian(folder.Weights.Slice(weights["w"], 4, 4)) == 2
                    && folder.Weights.Slice(weights["b"], 0, 2).SequenceEqual((ReadOnlySpan<byte>)[128, 63]),
                "the numbers of a weight are wrong"
            );
        }

        context.WriteFile(directory, "model.safetensors.index.json", """{"weight_map":{"w":"../a.safetensors"}}"""u8);
        RequireRefused<MalformedFileException>(context, directory, "no plain name");

        static byte[] File(string header, byte[] data) =>
            [.. BitConverter.GetBytes((long)header.Length), .. Encoding.ASCII.GetBytes(header), .. data];
    }

    private static void RequireRefused<T>(CheckContext context, string path, string reason)
        where T : FileFormatException
    {
        string? message = null;
        try
        {
            ModelFolder.Open(path, InferenceLimits.Default, CancellationToken.None).Dispose();
        }
        catch (T e)
        {
            message = e.Message;
        }

        context.Require(
            message?.Contains(reason, StringComparison.Ordinal) == true,
            $"expected a failure with '{reason}', and it is: {message ?? "none"}"
        );
    }
}
