using System;
using System.Collections.Generic;
using System.IO;
using Darkraise.Games.SpaceRanger.Quests.Io;
using Darkraise.Games.SpaceRanger.Quests.Model;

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

    /// <summary>Legacy .qm test quests: the product reads .qmm only, so they load through the test-only QmLoader.</summary>
    public static IReadOnlyList<string> QmNames { get; } =
    [
        "test.qm",
        "test2.qm",
        "test3.qm",
        "test4.qm",
        "test4-forqmm.qm",
        "test5.qm",
        "test5-emptyloctext-emptyloc-autojump.qm",
        "test5-emptyloctext-emptyloc-noautojump.qm",
        "test5-emptystart-usingformula.qm",
        "test5-emptystart-usingorder.qm",
        "test6.qm",
        "test6-empty.qm",
        "test9-loop-qm.qm",
        "test10-locationtexts.qm",
        "test11-critonlocation.qm",
        "saveAndValidation.qm",
    ];

    public static QuestDocument LoadQuest(string name) =>
        name.EndsWith(".qm", StringComparison.Ordinal) ? Player.QmLoader.Read(Load(name)) : QuestReader.Read(Load(name));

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
