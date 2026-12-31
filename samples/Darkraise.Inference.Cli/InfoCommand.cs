using System.Globalization;
using Darkraise.Inference.Translation;

namespace Darkraise.Inference.Cli;

/// <summary>Says what a model is, what it runs on, and which graphics cards there are.</summary>
internal static class InfoCommand
{
    internal static Task<int> RunAsync(CommandLine line)
    {
        ModelOptions options = new(line);
        using MarianTranslator translator = options.Load(line.TakeArguments(1, 1)[0]);
        LocalModelInfo info = translator.Info;
        Write("name", info.Name);
        Write("architecture", info.Architecture);
        Write("parameters", info.Parameters.ToString("N0", CultureInfo.InvariantCulture));
        Write("layers", info.LayerCount.ToString(CultureInfo.InvariantCulture));
        Write("context", $"{info.ContextLength} tokens");
        Write("weights", info.WeightTypes);
        Write("markers", info.KnowsMarkers ? "yes" : "no");
        Write("device", $"{translator.Device.Name} ({translator.Device.Backend}, {translator.Device.Details})");
        if (translator.Device.FallbackReason is { } reason)
            Write("fallback", reason);
        foreach (GpuDevice card in GpuDevices.List())
            Write("graphics card", card.WhyUnusable is { } why ? $"{card.Name}: {why}" : card.Name);
        return Task.FromResult(0);

        static void Write(string name, string value) => Console.Out.WriteLine($"{name + ':', -15}{value}");
    }
}
