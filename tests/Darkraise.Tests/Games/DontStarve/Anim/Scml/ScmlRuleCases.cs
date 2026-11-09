namespace Darkraise.Tests.Games.DontStarve.Anim.Scml;

using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Anim.Scml;
using static Darkraise.Tests.Games.DontStarve.Anim.Scml.ScmlImportKit;

internal sealed record ScmlRuleCase(
    string Name,
    ScmlProject Project,
    string? Refusal = null,
    Action<ScmlImportResult>? Check = null
);

internal static class ScmlRuleCases
{
    private static int[] Counts(ScmlImportResult r, string animation) =>
        r.Anim.Animations.Single(a => a.Name == animation).Frames.Select(f => f.Elements.Count).ToArray();

    public static IReadOnlyList<ScmlRuleCase> All() =>
        [
            Gap(),
            ForcedKeys(),
            LoopBlend(),
            ShorterArc(),
            AlphaThreshold(),
            Bones(),
            MissingBone(),
            PivotSwitch(),
            BuildDurations(),
            BuildPlayerDurations(),
            LayerCut(),
            FacingSuffixes(),
            ZOrder(),
            NonContiguousBounds(),
        ];

    private static ScmlAnimation GapClip(int id, string name, bool looping) =>
        Clip(
            id,
            name,
            150,
            looping,
            [MKey(0, 0, Ref(0, 0, 0)), MKey(1, 100)],
            Line(0, "L", TKey(0, 0, Obj(0, 0)), TKey(1, 50, Obj(0, 0, 10)))
        );

    // Nothing is drawn more than 25 ms after a timeline's last key unless the animation loops or the key is forced.
    private static ScmlRuleCase Gap() =>
        new(
            "gap-after-last-key",
            Single(GapClip(0, "gap", false), GapClip(1, "gap_loop", true)),
            Check: r =>
            {
                Assert.Equal(new[] { 1, 1, 1, 1, 0, 0 }, Counts(r, "gap"));
                Assert.Equal(new[] { 1, 1, 1, 1, 1, 1 }, Counts(r, "gap_loop"));
            }
        );

    // Forced keys come from the mainline key with the greatest time only, as (timeline id, key id) pairs tested against
    // (timeline index, key position); a mainline whose keys all sit at t = 0 forces nothing.
    private static ScmlRuleCase ForcedKeys() =>
        new(
            "forced-keys",
            Single(
                Clip(
                    0,
                    "forced",
                    125,
                    false,
                    [MKey(0, 0, Ref(0, 0, 0)), MKey(1, 100, Ref(0, 1, 0))],
                    Line(0, "early", TKey(0, 0, Obj(0, 0)), TKey(1, 25, Obj(0, 0, 5))),
                    Line(1, "late", TKey(0, 75, Obj(0, 1)))
                ),
                Clip(
                    1,
                    "allzero",
                    100,
                    false,
                    [MKey(0, 0, Ref(0, 0, 0)), MKey(1, 0, Ref(0, 0, 1))],
                    Line(0, "L", TKey(0, 0, Obj(0, 0)), TKey(1, 25, Obj(0, 0, 5)))
                ),
                Clip(
                    2,
                    "ids",
                    125,
                    false,
                    [MKey(0, 0, Ref(0, 7, 0)), MKey(1, 100, Ref(0, 3, 0))],
                    Line(7, "first", TKey(0, 0, Obj(0, 0))),
                    Line(3, "second", TKey(0, 75, Obj(0, 1)))
                )
            ),
            Check: r =>
            {
                Assert.Equal(new[] { 2, 2, 2, 1, 1 }, Counts(r, "forced"));
                Assert.Equal(new[] { 1, 1, 1, 0 }, Counts(r, "allzero"));
                Assert.Equal(new[] { 1, 1, 0, 1, 1 }, Counts(r, "ids"));
            }
        );

    private static ScmlRuleCase LoopBlend() =>
        new(
            "looping-blend",
            Single(
                Clip(
                    0,
                    "loop",
                    100,
                    true,
                    [MKey(0, 0, Ref(0, 0, 0)), MKey(1, 50, Ref(0, 0, 1))],
                    Line(0, "L", TKey(0, 0, Obj(0, 0, 0)), TKey(1, 50, Obj(0, 0, 40)))
                )
            ),
            Check: r =>
            {
                var tx = r.Anim.Animations.Single().Frames.Select(f => f.Elements[0].Tx).ToArray();
                Assert.Equal(4, tx.Length);
                float[] expected = [0, 20, 40, 20];
                for (int i = 0; i < 4; i++)
                    Assert.True(Math.Abs(expected[i] - tx[i]) < 1e-3, $"frame {i}: Tx {tx[i]}");
            }
        );

    private static ScmlRuleCase ShorterArc() =>
        new(
            "shorter-arc",
            Single(
                Clip(
                    0,
                    "arc",
                    100,
                    false,
                    [MKey(0, 0, Ref(0, 0, 0)), MKey(1, 50, Ref(0, 0, 1))],
                    Line(0, "L", TKey(0, 0, Obj(0, 0, angle: 350)), TKey(1, 50, Obj(0, 0, angle: 10)))
                )
            ),
            Check: r =>
            {
                var middle = r.Anim.Animations.Single().Frames[1].Elements[0];
                Assert.True(Math.Abs(middle.A - 1) < 1e-3 && Math.Abs(middle.B) < 1e-3, $"frame 1: ({middle.A}, {middle.B})");
            }
        );

    private static ScmlRuleCase AlphaThreshold() =>
        new(
            "alpha-0.49-and-0.5",
            Single(
                Clip(
                    0,
                    "alpha",
                    50,
                    false,
                    [MKey(0, 0, Ref(0, 0, 0, 1), Ref(1, 1, 0))],
                    Line(0, "lo", TKey(0, 0, Obj(0, 0, alpha: 0.49f))),
                    Line(1, "hi", TKey(0, 0, Obj(0, 0, alpha: 0.5f)))
                )
            ),
            Check: r =>
            {
                var frames = r.Anim.Animations.Single().Frames;
                Assert.Equal(new[] { 1, 1 }, frames.Select(f => f.Elements.Count).ToArray());
                Assert.All(frames, f => Assert.Equal(KleiHash.Of("hi"), f.Elements[0].LayerHash));
            }
        );

    private static ScmlRuleCase Bones() =>
        new(
            "bone-flattening",
            Single(
                Clip(
                    0,
                    "bones",
                    100,
                    true,
                    [new ScmlMainlineKey(0, 0, [new ScmlBoneRef(0, -1, 1, 0)], [new ScmlObjectRef(0, 0, 0, 0, 0)])],
                    Line(0, "L", TKey(0, 0, Obj(0, 0, 5))),
                    new ScmlTimeline(1, "arm", "bone", [new ScmlTimelineKey(0, 0, 1, null, new ScmlBone(10, 0, 0, 2, 2))])
                )
            ),
            Check: r => Assert.Equal(new[] { 1, 1, 1, 1 }, Counts(r, "bones"))
        );

    private static ScmlRuleCase MissingBone() =>
        new(
            "missing-bone-on-first-key",
            Single(
                Clip(
                    0,
                    "bones",
                    100,
                    true,
                    [
                        new ScmlMainlineKey(0, 0, [], [new ScmlObjectRef(0, -1, 0, 0, 0)]),
                        new ScmlMainlineKey(1, 50, [new ScmlBoneRef(0, -1, 1, 1)], [new ScmlObjectRef(0, 0, 0, 1, 0)]),
                    ],
                    Line(0, "L", TKey(0, 0, Obj(0, 0)), TKey(1, 50, Obj(0, 0, 5))),
                    new ScmlTimeline(
                        1,
                        "arm",
                        "bone",
                        [
                            new ScmlTimelineKey(0, 0, 1, null, new ScmlBone(0, 0, 0, 1, 1)),
                            new ScmlTimelineKey(1, 50, 1, null, new ScmlBone(10, 0, 0, 1, 1)),
                        ]
                    )
                )
            ),
            Refusal: "Bone 'arm' doesn't exist on first key frame."
        );

    // The second key shows a file of another folder and sets no pivots, so the element moves by the pivot difference.
    private static ScmlRuleCase PivotSwitch() =>
        new(
            "file-switch-without-key-pivots",
            Single(
                Clip(
                    0,
                    "switch",
                    100,
                    false,
                    [MKey(0, 0, Ref(0, 0, 0)), MKey(1, 50, Ref(0, 0, 1))],
                    Line(0, "L", TKey(0, 0, Obj(0, 0)), TKey(1, 50, Obj(1, 0)))
                )
            ),
            Check: r =>
            {
                var frames = r.Anim.Animations.Single().Frames;
                Assert.Equal(KleiHash.Of("a"), frames[0].Elements[0].SymbolHash);
                Assert.Equal(KleiHash.Of("b"), frames[2].Elements[0].SymbolHash);
                Assert.True(Math.Abs(frames[2].Elements[0].Tx - frames[0].Elements[0].Tx) > 1);
            }
        );

    private static ScmlAnimation Simple(int id, string name) =>
        Clip(id, name, 50, true, [MKey(0, 0, Ref(0, 0, 0))], Line(0, "L", TKey(0, 0, Obj(0, 0))));

    private static ScmlRuleCase BuildDurations() =>
        new(
            "build-animation-durations-10",
            Single(Simple(0, "BUILD"), Simple(1, "idle")),
            Check: r => Assert.All(r.Build.Symbols.SelectMany(s => s.Frames), f => Assert.Equal(10u, f.Duration))
        );

    private static ScmlRuleCase BuildPlayerDurations() =>
        new(
            "build-player-durations-1",
            Single(Simple(0, "BUILD_PLAYER"), Simple(1, "idle")),
            Check: r => Assert.All(r.Build.Symbols.SelectMany(s => s.Frames), f => Assert.Equal(1u, f.Duration))
        );

    private static ScmlRuleCase LayerCut() =>
        new(
            "layer-name-cut",
            Single(
                Clip(
                    0,
                    "cut",
                    50,
                    true,
                    [MKey(0, 0, Ref(0, 0, 0, 3), Ref(1, 1, 0, 2), Ref(2, 2, 0, 1), Ref(3, 3, 0, 0))],
                    Line(0, "leg_0", TKey(0, 0, Obj(0, 0))),
                    Line(1, "hat1", TKey(0, 0, Obj(0, 0))),
                    Line(2, "0abc", TKey(0, 0, Obj(0, 0))),
                    Line(3, "x/leg_0", TKey(0, 0, Obj(0, 0)))
                )
            ),
            Check: r =>
            {
                var layers = r.Anim.Animations.Single().Frames[0].Elements.Select(e => e.LayerHash).Order().ToArray();
                var expected = new[] { "leg", "ha", "0abc", "leg" }.Select(n => KleiHash.Of(n)).Order().ToArray();
                Assert.Equal(expected, layers);
            }
        );

    private static ScmlRuleCase FacingSuffixes() =>
        new(
            "facing-suffixes",
            Single(
                Simple(0, "walk_upside"),
                Simple(1, "walk_downside"),
                Simple(2, "run_up"),
                Simple(3, "run_side"),
                Simple(4, "plain")
            ),
            Check: r =>
            {
                var got = r.Anim.Animations.Select(a => (a.Name, a.Facing)).ToArray();
                var expected = new (string, AnimFacing)[]
                {
                    ("walk", AnimFacing.UpLeft | AnimFacing.UpRight),
                    ("walk", AnimFacing.DownLeft | AnimFacing.DownRight),
                    ("run", AnimFacing.Up),
                    ("run", AnimFacing.Left | AnimFacing.Right),
                    ("plain", (AnimFacing)255),
                };
                Assert.Equal(expected, got);
            }
        );

    // z converts to max_z - z (max_z is the timeline count) and sorts ascending, stable: the largest z is element 0.
    private static ScmlRuleCase ZOrder() =>
        new(
            "z-order",
            Single(
                Clip(
                    0,
                    "zorder",
                    50,
                    true,
                    [MKey(0, 0, Ref(0, 0, 0, 5), Ref(1, 1, 0, 5), Ref(2, 2, 0, 9), Ref(3, 3, 0, 1))],
                    Line(0, "mid", TKey(0, 0, Obj(0, 0))),
                    Line(1, "tie", TKey(0, 0, Obj(0, 0))),
                    Line(2, "top", TKey(0, 0, Obj(0, 0))),
                    Line(3, "low", TKey(0, 0, Obj(0, 0)))
                )
            ),
            Check: r =>
            {
                var elements = r.Anim.Animations.Single().Frames[0].Elements;
                Assert.Equal(
                    new[] { "top", "mid", "tie", "low" }.Select(n => KleiHash.Of(n)).ToArray(),
                    elements.Select(e => e.LayerHash).ToArray()
                );
                float[] z = [-5f, -2.5f, 0f, 2.5f];
                for (int i = 0; i < 4; i++)
                    Assert.True(Math.Abs(z[i] - elements[i].Z) < 1e-4, $"element {i}: z {elements[i].Z}");
            }
        );

    // Symbol "c" has frame numbers 1 and 2; Klei indexes the frame list with the number, so number 1 reads file 2's size
    // and pivot (30 x 40, build pivot (15, 20)). A number at or past the list's end crashes scml.exe (main.cpp:987 passes
    // no arguments to its warning), so the case draws only in-range numbers.
    private static ScmlRuleCase NonContiguousBounds() =>
        new(
            "non-contiguous-frame-numbers",
            Project(
                [Folder(0, "c", SFile(1, "c/c-1.png", 10, 20), SFile(2, "c/c-2.png", 30, 40, 0f, 1f))],
                Entity(0, "ent", Clip(0, "bounds", 50, true, [MKey(0, 0, Ref(0, 0, 0))], Line(0, "one", TKey(0, 0, Obj(0, 1)))))
            ),
            Check: r =>
            {
                var frame = r.Anim.Animations.Single().Frames[0];
                Assert.Single(frame.Elements);
                Assert.Equal((15f, 20f, 17f, 22f), (frame.X, frame.Y, frame.Width, frame.Height));
            }
        );
}
