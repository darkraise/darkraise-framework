using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Documents.Commands;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Tiles;

namespace Darkraise.AotTests.Modules;

internal static class EngineChecks
{
    private const int Width = 64;
    private const int Height = 48;

    internal static void Register(List<Check> checks) =>
        checks.Add(new("Imaging", "a two-layer document round-trips through .dfp", DocumentRoundTrip));

    internal static EngineOptions OptionsFor(string directory) =>
        new()
        {
            ScratchDirectory = Path.Combine(directory, "scratch"),
            Recovery = new RecoveryOptions { RecoveryDirectory = Path.Combine(directory, "recovery") },
            ApplicationName = "darkraise-aot",
        };

    internal static EngineRuntime CreateRuntime(string directory) => EngineRuntime.Create(OptionsFor(directory));

    private static void DocumentRoundTrip(CheckContext context)
    {
        string directory = context.CreateTempDirectory();
        Random random = context.Random(30);
        byte[] bottomPixels = new byte[Width * Height * 4];
        byte[] topPixels = new byte[Width * Height * 4];
        random.NextBytes(bottomPixels);
        random.NextBytes(topPixels);

        Task.Run(() => RoundTripAsync(context, directory, bottomPixels, topPixels)).GetAwaiter().GetResult();
    }

    // A failed command reports through its result, not an exception, and an empty layer still round-trips.
    private static async Task ExecuteAsync(CheckContext context, Document document, string step, DocumentCommand command)
    {
        CommandResult result = await document.ExecuteAsync(command);
        context.Require(result.Succeeded, $"{step} failed: {result.Failure?.Code} {result.Failure?.Message}");
    }

    private static async Task RoundTripAsync(CheckContext context, string directory, byte[] bottomPixels, byte[] topPixels)
    {
        EngineRuntime runtime = CreateRuntime(directory);
        Document? original = null;
        Document? reopened = null;
        try
        {
            RectI canvas = new(0, 0, Width, Height);
            original = await runtime.Documents.CreateAsync(
                new SizeI(Width, Height),
                72,
                ColorDepth.Bpc8,
                ColorProfileId.SRgb,
                BackgroundFill.Transparent
            );
            LayerId bottom = original.CurrentRevision.Root.Children[0].Id;
            await ExecuteAsync(context, original, "write the bottom layer", new WriteRectCommand(bottom, canvas, bottomPixels));
            await ExecuteAsync(
                context,
                original,
                "name the bottom layer",
                new SetLayerPropertiesCommand(bottom, new LayerPropertyChanges(Name: "bottom"))
            );
            await ExecuteAsync(context, original, "add the top layer", new AddEmptyLayerCommand("top"));
            LayerId top = original.CurrentRevision.Root.Children.Single(c => c.Id != bottom).Id;
            await ExecuteAsync(context, original, "write the top layer", new WriteRectCommand(top, canvas, topPixels));
            await ExecuteAsync(
                context,
                original,
                "blend the top layer",
                new SetLayerPropertiesCommand(top, new LayerPropertyChanges(BlendMode: BlendMode.Multiply))
            );

            string path = Path.Combine(directory, "round-trip.dfp");
            await runtime.Documents.SaveAsync(original, path);
            reopened = (await runtime.Documents.OpenDfpAsync(path)).Document;

            RequireSameLayers(context, original, reopened);
            context.Require(
                Composite(original, canvas).AsSpan().SequenceEqual(Composite(reopened, canvas)),
                "the reopened document composites differently"
            );
        }
        finally
        {
            try
            {
                if (reopened is not null)
                    await runtime.Documents.CloseAsync(reopened.Id);
                if (original is not null)
                    await runtime.Documents.CloseAsync(original.Id);
            }
            finally
            {
                await runtime.DisposeAsync();
            }
        }
    }

    private static void RequireSameLayers(CheckContext context, Document original, Document reopened)
    {
        IReadOnlyList<LayerNode> before = original.CurrentRevision.Root.Children;
        IReadOnlyList<LayerNode> after = reopened.CurrentRevision.Root.Children;
        context.Require(after.Count == 2 && before.Count == 2, $"the reopened document has {after.Count} layers, expected 2");
        context.Require(before[0].Name != before[1].Name, "the layers' names are not distinct");
        for (int i = 0; i < before.Count; i++)
        {
            context.Require(after[i].Name == before[i].Name, $"layer {i} is named {after[i].Name}, expected {before[i].Name}");
            context.Require(after[i].BlendMode == before[i].BlendMode, $"layer {i} blends as {after[i].BlendMode}");
            RasterLayer a = (RasterLayer)before[i];
            RasterLayer b = (RasterLayer)after[i];
            using TileReadLease tileA = a.Surface.ReadTile(new TileIndex(0, 0));
            using TileReadLease tileB = b.Surface.ReadTile(new TileIndex(0, 0));
            context.Require(tileA.Pixels.SequenceEqual(tileB.Pixels), $"layer {i}'s pixels differ");
        }

        context.Require(before.Any(l => l.BlendMode != BlendMode.Normal), "no layer has a non-normal blend mode");
    }

    private static byte[] Composite(Document document, RectI canvas)
    {
        using CompositePin pin = document.PinForComposite();
        using CompositeReadLease lease = document.Composite.ReadCompositeRegion(pin.Revision, pin.Stamp, canvas);
        return lease.Pixels.ToArray();
    }
}
