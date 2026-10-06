using System;
using System.Collections.Generic;
using System.IO;

namespace Darkraise.Tests.Games.SpaceRanger.Quests;

/// <summary>The test quests vendored from upstream space-rangers-quest (MIT, see THIRD-PARTY-NOTICES.md).</summary>
internal static class QuestFixtures
{
    public static IReadOnlyList<string> Names { get; } =
    [
        "limitedLocation.qmm",
        "mediatest.qmm",
        "qmreader-1.qmm",
        "test10-deadly-loc.qmm",
        "test10-locationtexts.qmm",
        "test4-forqmm.qmm",
        "test5-emptyloctext-emptyloc-autojump.qmm",
        "test5-emptyloctext-emptyloc-noautojump.qmm",
        "test6.qmm",
        "test8-emptyloc.qmm",
        "test9-loop.qmm",
    ];

    public static IEnumerable<object[]> All()
    {
        foreach (string name in Names)
            yield return [name];
    }

    public static byte[] Load(string name)
    {
        using var stream =
            typeof(QuestFixtures).Assembly.GetManifestResourceStream("Darkraise.Tests.Quests." + name)
            ?? throw new InvalidOperationException($"Missing quest fixture {name}.");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }
}
