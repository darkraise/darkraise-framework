using System.Diagnostics.CodeAnalysis;
using System.Globalization;

namespace Darkraise.Win32UI.Scenes;

internal sealed record RunnerArguments(
    IReadOnlyList<string> Scenes,
    int? Frames,
    int Warmup,
    string Commit,
    string Machine,
    string? JsonPath,
    bool List
)
{
    internal static bool TryParse(
        string[] args,
        IReadOnlyList<string> knownIds,
        [NotNullWhen(true)] out RunnerArguments? arguments,
        [NotNullWhen(false)] out string? error
    )
    {
        arguments = null;
        IReadOnlyList<string> scenes = knownIds;
        int? frames = null;
        int warmup = 30;
        string commit = "";
        string machine = "";
        string? jsonPath = null;
        bool list = false;

        for (int index = 0; index < args.Length; index++)
        {
            string name = args[index];
            if (name == "--list")
            {
                list = true;
                continue;
            }

            if (name is not ("--scene" or "--frames" or "--warmup" or "--commit" or "--machine" or "--json"))
            {
                error = $"unknown argument '{name}'";
                return false;
            }

            if (++index == args.Length)
            {
                error = $"{name} needs a value";
                return false;
            }

            string value = args[index];
            switch (name)
            {
                case "--scene":
                    string[] ids = value.Split(',');
                    foreach (string id in ids)
                    {
                        if (!knownIds.Contains(id))
                        {
                            error = $"--scene: '{id}' is not a scene (--list prints them)";
                            return false;
                        }
                    }

                    scenes = ids;
                    break;
                case "--frames":
                    if (!TryParseCount(value, out int parsedFrames) || parsedFrames < 1)
                    {
                        error = $"--frames takes an integer of 1 or more, not '{value}'";
                        return false;
                    }

                    frames = parsedFrames;
                    break;
                case "--warmup":
                    if (!TryParseCount(value, out warmup))
                    {
                        error = $"--warmup takes an integer of 0 or more, not '{value}'";
                        return false;
                    }

                    break;
                case "--commit":
                    commit = value;
                    break;
                case "--machine":
                    machine = value;
                    break;
                default:
                    jsonPath = value;
                    break;
            }
        }

        arguments = new RunnerArguments(scenes, frames, warmup, commit, machine, jsonPath, list);
        error = null;
        return true;
    }

    private static bool TryParseCount(string text, out int count) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out count);
}
