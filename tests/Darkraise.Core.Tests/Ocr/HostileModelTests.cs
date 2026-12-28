using Darkraise.Imaging;
using Darkraise.Imaging.Pixels;
using Darkraise.Ocr;
using Darkraise.Ocr.Models;
using Darkraise.Testing;
using Layers = Darkraise.Tests.Ocr.TinyModel.Layers;

namespace Darkraise.Tests.Ocr;

public sealed class HostileModelTests
{
    [Fact]
    public void A_model_that_is_cut_off_is_refused()
    {
        byte[] model = new TinyModel().ToArray();

        for (int length = 0; length < model.Length; length += 7)
        {
            byte[] cut = model[..length];
            Assert.ThrowsAny<FileFormatException>(() => TextRecognizer.Create(cut));
        }
    }

    [Fact]
    public void A_character_that_has_the_label_for_none_is_refused() =>
        Refuse(
            new TinyModel
            {
                Codes =
                [
                    [0],
                    [1, TinyModel.NullLabel],
                    [2],
                    [3],
                    [TinyModel.NullLabel],
                ],
            }
        );

    [Fact]
    public void A_model_without_a_label_for_no_character_is_refused() =>
        Refuse(
            new TinyModel
            {
                Codes =
                [
                    [0],
                    [1],
                    [2],
                    [3],
                ],
            }
        );

    [Fact]
    public void Labels_that_the_network_lacks_are_refused() =>
        Refuse(
            new TinyModel
            {
                Codes =
                [
                    [0],
                    [1],
                    [2],
                    [30],
                    [TinyModel.NullLabel],
                ],
            }
        );

    [Fact]
    public void Probabilities_before_the_end_are_refused() =>
        Refuse(new TinyModel { Network = Network(TinyModel.Reader(true), Square("Tanh", 5, true)) });

    [Fact]
    public void Probabilities_beside_another_layer_are_refused() =>
        Refuse(new TinyModel { Network = Network(Layers.Holder("Parallel", TinyModel.Reader(true), TinyModel.Reader(true))) });

    [Fact]
    public void Weights_of_two_kinds_are_refused() =>
        Refuse(new TinyModel { Network = Network(Square("Tanh", TinyModel.Height, false), TinyModel.Reader(true)) });

    [Fact]
    public void Layers_that_do_not_fit_together_are_refused() =>
        Refuse(new TinyModel { Network = Network(Square("Tanh", 5, true), TinyModel.Reader(true)) });

    [Fact]
    public void Layers_within_layers_without_end_are_refused()
    {
        byte[] layer = Square("Tanh", 1, true);
        for (int i = 0; i < 40; i++)
            layer = Layers.Series(layer);

        Refuse(new TinyModel { Network = Layers.Series(Layers.Input(TinyModel.Height), layer) });
    }

    [Fact]
    public void Colour_models_are_refused() =>
        Assert.Throws<UnsupportedFormatException>(() =>
            TextRecognizer.Create(
                new TinyModel { Network = Layers.Series(Layers.Input(36, 3), TinyModel.Reader(true)) }.ToArray()
            )
        );

    [Fact]
    public void A_network_that_asks_for_much_memory_is_stopped()
    {
        // Each layer keeps the line at its full size, with ever more features.
        byte[][] wide = [.. Enumerable.Range(0, 400).Select(_ => Layers.Holder("RTLReversed", Square("Tanh", 243, true)))];
        byte[] network = Layers.Series([
            Layers.Input(TinyModel.Height),
            Layers.Block("Convolve", 1, 4, 13),
            .. wide,
            Outputs(243),
        ]);
        TextRecognizer recognizer = TextRecognizer.Create(
            new TinyModel
            {
                Network = network,
                Null = 1,
                Codes =
                [
                    [0],
                    [1],
                ],
            }.ToArray()
        );
        using PixelBuffer picture = new TinyPage(20_000, TinyModel.Height).ToPicture();

        Assert.Throws<ImageLimitExceededException>(() =>
            recognizer.Read(
                picture,
                new TextRecognizerOptions { Layout = TextLayout.Line },
                TestContext.Current.CancellationToken
            )
        );
    }

    [Theory]
    [InlineData("Series")]
    [InlineData("Parallel")]
    public void Sizes_that_do_not_fit_a_number_are_refused(string kind)
    {
        // Each gives 65,535 features, or makes the line that much narrower.
        byte[] layer = kind == "Series" ? Layers.Block("Maxpool", 1, 65_535, 1) : Layers.Block("Reconfig", 1, 65_535, 1);

        Refuse(new TinyModel { Network = Network(Layers.Holder(kind, [.. Enumerable.Repeat(layer, 33_000)])) });
    }

    [Fact]
    public void A_line_that_a_model_cannot_read_ends_the_page_with_its_own_failure()
    {
        // The line stays 36 places high, which are no lines of text.
        byte[] network = Layers.Series(Layers.Input(TinyModel.Height), Outputs(1));
        TextRecognizer recognizer = TextRecognizer.Create(
            new TinyModel
            {
                Network = network,
                Null = 1,
                Codes =
                [
                    [0],
                    [1],
                ],
            }.ToArray()
        );
        using PixelBuffer picture = new TinyPage(300, 200).Write(20, 20, "CABCA").Write(20, 80, "CABCA").ToPicture();

        Assert.ThrowsAny<FileFormatException>(() =>
            recognizer.Read(picture, new TextRecognizerOptions { FindRotation = false }, TestContext.Current.CancellationToken)
        );
    }

    [Fact]
    public void Characters_without_end_are_refused()
    {
        byte[] part = new byte[1 << 20];
        part.AsSpan().Fill((byte)'\n');
        "9999999\n"u8.CopyTo(part);

        Assert.Throws<MalformedFileException>(() => new CharacterSet(part));
    }

    private static byte[] Network(params byte[][] layers) =>
        Layers.Series([Layers.Input(TinyModel.Height), Layers.Block("Reconfig", 1, 1, TinyModel.Height), .. layers]);

    // Zeros, which cost least to multiply.
    private static byte[] Square(string kind, int size, bool isBytes) =>
        Layers.FullyConnected(kind, [.. Enumerable.Range(0, size).Select(_ => new double[size + 1])], isBytes);

    private static byte[] Outputs(int inputs) =>
        Layers.FullyConnected("Softmax", [new double[inputs + 1], new double[inputs + 1]], true);

    private static void Refuse(TinyModel model) =>
        Assert.Throws<MalformedFileException>(() => TextRecognizer.Create(model.ToArray()));
}
