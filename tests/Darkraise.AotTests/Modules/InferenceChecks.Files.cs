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
}
