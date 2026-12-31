using System.Buffers.Binary;
using Darkraise.Inference;
using Darkraise.Inference.Compute;
using Darkraise.Inference.Files;
using Darkraise.IO;

namespace Darkraise.Tests.Inference.Files;

/// <summary>What the readers of all formats have in common.</summary>
public sealed class WeightContainerTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("darkraise-weights-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Fact]
    public void Every_format_gives_the_same_tensors()
    {
        byte[] matrix = Ct2File.Floats([.. Enumerable.Range(0, 35).Select(i => MathF.Sin(i))]),
            halves = [.. Enumerable.Range(0, 7).SelectMany(i => BitConverter.GetBytes((Half)(i / 3f)))];
        byte[] torch = TorchFile.State(
            ("layer.weight", TorchFile.Tensor(TorchFile.Storage("0", 35), 0, [5, 7], [7, 1])),
            ("layer.bias", TorchFile.Tensor(TorchFile.Storage("1", 7, TorchFile.HalfType), 0, [7], [1]))
        );
        InferenceLimits limits = InferenceLimits.Default;
        CancellationToken token = TestContext.Current.CancellationToken;
        IWeightContainer[] containers =
        [
            new Ct2Container(
                MappedFile.FromMemory(
                    Ct2File.Write([
                        Ct2File.Variable("layer.weight", Ct2File.F32, [5, 7], matrix),
                        Ct2File.Variable("layer.bias", Ct2File.F16, [7], halves),
                    ])
                ),
                limits,
                token
            ),
            new PyTorchContainer(MappedFile.FromMemory(TorchFile.Zip(torch, ("0", matrix), ("1", halves))), limits, token),
            new GgufContainer(
                [
                    MappedFile.FromMemory(
                        GgufFile.Write(
                            [],
                            ("layer.weight", GgufFile.F32, [7, 5], matrix),
                            ("layer.bias", GgufFile.F16, [7], halves)
                        )
                    ),
                ],
                limits,
                token
            ),
            new SafetensorsContainer(
                [
                    MappedFile.FromMemory(
                        SafetensorsFile.Write(("layer.bias", "F16", [7], halves), ("layer.weight", "F32", [5, 7], matrix))
                    ),
                ],
                null,
                limits,
                token
            ),
        ];

        foreach (IWeightContainer container in containers)
        {
            Assert.Equal(["layer.bias", "layer.weight"], container.Weights.Keys.Order(StringComparer.Ordinal));
            WeightEntry weight = container.Weights["layer.weight"],
                bias = container.Weights["layer.bias"];
            Assert.Equal((TensorType.F32, 140L), (weight.Type, weight.Length));
            Assert.Equal([5, 7], weight.Shape);
            Assert.Equal(matrix, container.Slice(weight, 0, 140).ToArray());
            Assert.Equal((TensorType.F16, 14L), (bias.Type, bias.Length));
            Assert.Equal([7], bias.Shape);
            Assert.Equal(halves, container.Slice(bias, 0, 14).ToArray());
            container.Dispose();
        }
    }

    [Fact]
    public void Weights_behind_four_gigabytes_are_read()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "a file with a hole takes its whole size there");
        // One weight of 3 GiB, one of 2 GiB, and one behind both; of all of them only the last number is written.
        const long first = 3L << 30,
            second = 2L << 30;
        ulong[] sizes = [1 << 20, (ulong)(first >> 22)];
        byte[] gguf = GgufFile.Header(
            [],
            GgufFile.Weight("a", GgufFile.F32, sizes, 0),
            GgufFile.Weight("b", GgufFile.F32, [1 << 20, (ulong)(second >> 22)], (ulong)first),
            GgufFile.Weight("c", GgufFile.F32, [2], (ulong)(first + second))
        );
        gguf = [.. gguf, .. new byte[(32 - (gguf.Length % 32)) % 32]];
        byte[] safetensors = SafetensorsFile.Raw(
            $"{{{SafetensorsFile.Weight("a", "F32", [(int)(first >> 22), 1 << 20], 0, first)},{SafetensorsFile.Weight("b", "F32", [(int)(second >> 22), 1 << 20], first, first + second)},{SafetensorsFile.Weight("c", "F32", [2], first + second, first + second + 8)}}}",
            []
        );

        foreach ((string name, byte[] header) in new[] { ("big.gguf", gguf), ("big.safetensors", safetensors) })
        {
            string path = Path.Combine(_folder, name);
            using (FileStream file = File.Create(path))
            {
                file.Write(header);
                file.SetLength(header.Length + first + second + 8);
                foreach ((long at, float number) in new[] { (first - 4, 1f), (first + second - 4, 2f), (first + second + 4, 3f) })
                {
                    file.Position = header.Length + at;
                    file.Write(BitConverter.GetBytes(number));
                }
            }

            MappedFile[] files = [MappedFile.Open(path)];
            using (
                IWeightContainer container = name.EndsWith("gguf", StringComparison.Ordinal)
                    ? new GgufContainer(files, InferenceLimits.Default, TestContext.Current.CancellationToken)
                    : new SafetensorsContainer(files, null, InferenceLimits.Default, TestContext.Current.CancellationToken)
            )
            {
                foreach ((string weight, float number) in new[] { ("a", 1f), ("b", 2f), ("c", 3f) })
                {
                    WeightEntry entry = container.Weights[weight];
                    Assert.Equal(number, BinaryPrimitives.ReadSingleLittleEndian(container.Slice(entry, entry.Length - 4, 4)));
                }

                Assert.Equal(first, container.Weights["a"].Length);
                Assert.Equal(header.Length + first + second, container.Weights["c"].Offset);
            }

            File.Delete(path);
        }
    }
}
