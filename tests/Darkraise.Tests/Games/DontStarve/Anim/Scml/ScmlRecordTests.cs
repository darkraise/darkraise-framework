namespace Darkraise.Tests.Games.DontStarve.Anim.Scml;

using System.Text;
using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Anim.Scml;
using static Darkraise.Tests.Games.DontStarve.Anim.Scml.ScmlImportKit;

public sealed class ScmlRecordTests
{
    // Animation 0 "walk" shows files a/0 and b/0 and no others; animation 1 "run" shows a/1; folder 2 is never referenced.
    internal static ScmlProject Base() =>
        Project(
            [.. StandardFolders(), Folder(2, "c", SFile(0, "c/c-0.png", 4, 4))],
            Entity(
                0,
                "ent",
                Clip(
                    0,
                    "walk",
                    100,
                    false,
                    [MKey(0, 0, Ref(0, 0, 0, 1), Ref(1, 1, 0, 0)), MKey(1, 50, Ref(0, 0, 1, 1))],
                    Line(0, "limb", TKey(0, 0, Obj(0, 0, 1, 2, 10, 1.5f, 0.5f, 1, 0.3f, 0.7f)), TKey(1, 50, Obj(0, 0, 3, 2))),
                    Line(1, "head", TKey(0, 0, Obj(1, 0, 5, 5)))
                ),
                Clip(1, "run", 100, true, [MKey(0, 0, Ref(0, 0, 0))], Line(0, "body", TKey(0, 0, Obj(0, 1))))
            )
        );

    internal static ScmlProject EditAnimAt(ScmlProject p, int index, Func<ScmlAnimation, ScmlAnimation> edit) =>
        p with
        {
            Entities =
            [
                p.Entities[0] with
                {
                    Animations = [.. p.Entities[0].Animations.Select((a, i) => i == index ? edit(a) : a)],
                },
            ],
        };

    private static ScmlProject EditAnim(ScmlProject p, Func<ScmlAnimation, ScmlAnimation> edit) => EditAnimAt(p, 0, edit);

    private static ScmlProject EditKey(ScmlProject p, int key, Func<ScmlTimelineKey, ScmlTimelineKey> edit) =>
        EditAnim(
            p,
            a =>
                a with
                {
                    Timelines =
                    [
                        a.Timelines[0] with
                        {
                            Keys = [.. a.Timelines[0].Keys.Select((k, i) => i == key ? edit(k) : k)],
                        },
                        .. a.Timelines.Skip(1),
                    ],
                }
        );

    private static ScmlProject EditObject(ScmlProject p, Func<ScmlObject, ScmlObject> edit) =>
        EditKey(p, 0, k => k with { Object = edit(k.Object!) });

    private static ScmlProject EditFile(ScmlProject p, int folder, Func<ScmlFile, ScmlFile> edit) =>
        p with
        {
            Folders = [.. p.Folders.Select(f => f.Id != folder ? f : f with { Files = [edit(f.Files[0]), .. f.Files.Skip(1)] })],
        };

    private static ScmlProject EditMainKey(ScmlProject p, int key, Func<ScmlMainlineKey, ScmlMainlineKey> edit) =>
        EditAnim(p, a => a with { Mainline = [.. a.Mainline.Select((m, i) => i == key ? edit(m) : m)] });

    private static string Fp(ScmlProject p) => ScmlRecord.Fingerprint(p, p.Entities[0], p.Entities[0].Animations[0]);

    [Fact]
    public void Fingerprint_ChangesWithEveryFieldThatDecidesTheFrames()
    {
        var edits = new (string Label, Func<ScmlProject, ScmlProject> Edit)[]
        {
            ("name", p => EditAnim(p, a => a with { Name = "walk2" })),
            ("length", p => EditAnim(p, a => a with { Length = 101 })),
            ("looping", p => EditAnim(p, a => a with { Looping = true })),
            ("mainline key time", p => EditMainKey(p, 1, m => m with { Time = 51 })),
            ("mainline key id", p => EditMainKey(p, 1, m => m with { Id = 7 })),
            ("ref z", p => EditMainKey(p, 0, m => m with { Objects = [m.Objects[0] with { ZIndex = 9 }, m.Objects[1]] })),
            ("ref parent", p => EditMainKey(p, 0, m => m with { Objects = [m.Objects[0] with { Parent = 3 }, m.Objects[1]] })),
            (
                "ref timeline",
                p => EditMainKey(p, 0, m => m with { Objects = [m.Objects[0] with { Timeline = 1 }, m.Objects[1]] })
            ),
            ("ref key", p => EditMainKey(p, 0, m => m with { Objects = [m.Objects[0] with { Key = 1 }, m.Objects[1]] })),
            (
                "timeline name",
                p => EditAnim(p, a => a with { Timelines = [a.Timelines[0] with { Name = "arm" }, a.Timelines[1]] })
            ),
            ("timeline id", p => EditAnim(p, a => a with { Timelines = [a.Timelines[0] with { Id = 5 }, a.Timelines[1]] })),
            ("key time", p => EditKey(p, 1, k => k with { Time = 49 })),
            ("key id", p => EditKey(p, 1, k => k with { Id = 9 })),
            ("object x", p => EditObject(p, o => o with { X = 1.5f })),
            ("object y", p => EditObject(p, o => o with { Y = 2.5f })),
            ("object angle", p => EditObject(p, o => o with { Angle = 11 })),
            ("object scale x", p => EditObject(p, o => o with { ScaleX = 1.6f })),
            ("object scale y", p => EditObject(p, o => o with { ScaleY = 0.6f })),
            ("object pivot x", p => EditObject(p, o => o with { PivotX = 0.31f })),
            ("object pivot y", p => EditObject(p, o => o with { PivotY = 0.71f })),
            ("object alpha", p => EditObject(p, o => o with { Alpha = 0.9f })),
            ("object folder", p => EditObject(p, o => o with { Folder = 1 })),
            ("object file", p => EditObject(p, o => o with { File = 1 })),
            ("file name", p => EditFile(p, 0, f => f with { Name = "a/other.png" })),
            ("file width", p => EditFile(p, 0, f => f with { Width = 21 })),
            ("file height", p => EditFile(p, 0, f => f with { Height = 11 })),
            ("file pivot x", p => EditFile(p, 0, f => f with { PivotX = 0.6f })),
            ("file pivot y", p => EditFile(p, 0, f => f with { PivotY = 0.6f })),
        };
        var project = Base();
        string baseline = Fp(project);
        foreach (var (label, edit) in edits)
            Assert.NotEqual(baseline, Fp(edit(project)));

        var untouched = new (string Label, Func<ScmlProject, ScmlProject> Edit)[]
        {
            ("spin", p => EditKey(p, 0, k => k with { Spin = -1 })),
            ("interval", p => EditAnim(p, a => a with { Interval = 33 })),
            ("an unreferenced file", p => EditFile(p, 2, f => f with { Width = 99 })),
            ("another animation", p => EditAnimAt(p, 1, a => a with { Name = "sprint", Length = 200 })),
            ("a folder name", p => p with { Folders = [p.Folders[0] with { Name = "zz" }, .. p.Folders.Skip(1)] }),
            ("the entity name", p => p with { Entities = [p.Entities[0] with { Name = "other" }] }),
            ("the generator version", p => p with { GeneratorVersion = "r11" }),
        };
        foreach (var (label, edit) in untouched)
            Assert.True(baseline == Fp(edit(project)), $"{label} must not change the fingerprint");
    }

    [Fact]
    public void Fingerprint_SurvivesWritingAndReadingTheProject()
    {
        var project = EditObject(
            Base(),
            o => o with { X = null, Y = null, PivotX = 1f / 3f, Angle = 12.345678f, ScaleX = 1.0000001f, Alpha = 0.1f }
        );
        using var stream = new MemoryStream();
        ScmlWriter.Write(stream, project);
        stream.Position = 0;
        var again = ScmlReader.Read(stream, "herta.scml");
        foreach (var animation in project.Entities[0].Animations)
        {
            var other = again.Entities[0].Animations.Single(a => a.Id == animation.Id);
            Assert.Equal(
                ScmlRecord.Fingerprint(project, project.Entities[0], animation),
                ScmlRecord.Fingerprint(again, again.Entities[0], other)
            );
        }
    }

    internal static ScmlRecord RecordOf(ScmlProject project)
    {
        var record = new ScmlRecord
        {
            BuildName = "wilson",
            AnimBinHash = "aa",
            BuildBinHash = null,
            AtlasHash = "bb",
        };
        record.Symbols.Add(
            new ScmlRecordSymbol
            {
                Hash = KleiHash.Of("a"),
                Name = "a",
                Frames = [new ScmlRecordSymbolFrame { Number = 0, Duration = 3 }],
            }
        );
        foreach (var entity in project.Entities)
        {
            var e = new ScmlRecordEntity { Id = entity.Id, Name = entity.Name };
            foreach (var animation in entity.Animations)
                e.Animations.Add(
                    new ScmlRecordAnimation
                    {
                        Id = animation.Id,
                        Name = animation.Name,
                        Facing = 255,
                        BankHash = KleiHash.Of(entity.Name),
                        BankName = entity.Name,
                        FrameRate = 30,
                        Fingerprint = ScmlRecord.Fingerprint(project, entity, animation),
                        Timelines =
                        [
                            new ScmlRecordTimeline
                            {
                                Id = 0,
                                LayerHash = 0xDEADBEEF,
                                SymbolHash = 7,
                            },
                        ],
                        Frames =
                        [
                            new ScmlRecordFrame
                            {
                                X = 1,
                                Y = 2,
                                Width = 3,
                                Height = 4,
                                Events = [11, 12],
                            },
                        ],
                    }
                );
            record.Entities.Add(e);
        }
        return record;
    }

    private static byte[] Bytes(ScmlRecord record)
    {
        using var ms = new MemoryStream();
        record.Write(ms);
        return ms.ToArray();
    }

    [Fact]
    public void WriteThenTryRead_KeepsEveryField()
    {
        var record = RecordOf(Base());
        byte[] bytes = Bytes(record);

        var read = ScmlRecord.TryRead(new MemoryStream(bytes), out string? warning);

        Assert.NotNull(read);
        Assert.Null(warning);
        Assert.Equal(bytes, Bytes(read!));
        Assert.Equal(
            ("wilson", "aa", (string?)null, "bb"),
            (read!.BuildName, read.AnimBinHash, read.BuildBinHash, read.AtlasHash)
        );
        var animation = read.Entities[0].Animations[1];
        Assert.Equal(
            ("run", (byte)255, KleiHash.Of("ent"), 30f),
            (animation.Name, animation.Facing, animation.BankHash, animation.FrameRate)
        );
        Assert.Equal(new uint[] { 11, 12 }, animation.Frames[0].Events.ToArray());
        Assert.Equal(0xDEADBEEFu, animation.Timelines[0].LayerHash);
    }

    [Fact]
    public void TryRead_UnreadableRecordsGiveNullAndTheStatedWarning()
    {
        foreach (string text in new[] { "not json", "", "null", """{"Version":1,"Entities":"x"}""" })
        {
            var read = ScmlRecord.TryRead(new MemoryStream(Encoding.UTF8.GetBytes(text)), out string? warning);
            Assert.Null(read);
            Assert.Equal("could not be read: it is not a valid record. Restore mode is unavailable.", warning);
        }

        var future = ScmlRecord.TryRead(
            new MemoryStream(Encoding.UTF8.GetBytes("""{"Version":2}""")),
            out string? versionWarning
        );
        Assert.Null(future);
        Assert.Equal("could not be read: version 2 is not supported. Restore mode is unavailable.", versionWarning);
    }

    private const string InvalidRecordWarning = "could not be read: it is not a valid record. Restore mode is unavailable.";

    private static ScmlRecord? ReadJson(string json, out string? warning) =>
        ScmlRecord.TryRead(new MemoryStream(Encoding.UTF8.GetBytes(json)), out warning);

    [Theory]
    [InlineData("""{"Version":1,"Symbols":[null]}""")]
    [InlineData("""{"Version":1,"Symbols":[{"Hash":1},null]}""")]
    [InlineData("""{"Version":1,"Entities":[null]}""")]
    [InlineData("""{"Version":1,"Symbols":[{"Frames":[null]}]}""")]
    [InlineData("""{"Version":1,"Entities":[{"Animations":[null]}]}""")]
    [InlineData("""{"Version":1,"Entities":[{"Animations":[{"Timelines":[null]}]}]}""")]
    [InlineData("""{"Version":1,"Entities":[{"Animations":[{"Frames":[null]}]}]}""")]
    [InlineData("""{"Version":1,"FrameHashes":{"a.png":null}}""")]
    public void TryRead_RejectsANullElementAsAnInvalidRecord(string json)
    {
        var read = ReadJson(json, out string? warning);

        Assert.Null(read);
        Assert.Equal(InvalidRecordWarning, warning);
    }

    // The serializer already rejects a null where the type forbids one; this pins that, so the walk above stays the
    // only thing standing between a null element and a caller.
    [Theory]
    [InlineData("""{"Version":1,"Symbols":null}""")]
    [InlineData("""{"Version":1,"Entities":null}""")]
    [InlineData("""{"Version":1,"FrameHashes":null}""")]
    [InlineData("""{"Version":1,"Symbols":[{"Frames":null}]}""")]
    [InlineData("""{"Version":1,"Entities":[{"Animations":null}]}""")]
    [InlineData("""{"Version":1,"Entities":[{"Animations":[{"Name":null}]}]}""")]
    [InlineData("""{"Version":1,"Entities":[{"Animations":[{"Fingerprint":null}]}]}""")]
    [InlineData("""{"Version":1,"Entities":[{"Animations":[{"Timelines":null}]}]}""")]
    [InlineData("""{"Version":1,"Entities":[{"Animations":[{"Frames":null}]}]}""")]
    [InlineData("""{"Version":1,"Entities":[{"Animations":[{"Frames":[{"Events":null}]}]}]}""")]
    public void TryRead_AlreadyRejectsANullWhereTheTypeForbidsOne(string json)
    {
        var read = ReadJson(json, out string? warning);

        Assert.Null(read);
        Assert.Equal(InvalidRecordWarning, warning);
    }

    [Fact]
    public void TryRead_KeepsARecordWhoseNullableNamesAreNull()
    {
        const string Json = """
            {"Version":1,
             "Symbols":[{"Name":null,"Frames":[]}],
             "Entities":[{"Name":null,"Animations":[{"BankName":null,"Timelines":[{"LayerName":null,"SymbolName":null}]}]}]}
            """;

        var read = ReadJson(Json, out string? warning);

        Assert.NotNull(read);
        Assert.Null(warning);
        Assert.Single(read!.Symbols);
        Assert.Single(read.Entities[0].Animations[0].Timelines);
    }

    [Fact]
    public void FileNameFor_IsTheStemWithTheRecordExtension()
    {
        Assert.Equal("herta.darkraise.json", ScmlRecord.FileNameFor("/mods/herta/exported/herta/herta.scml"));
        Assert.Equal("a.b.darkraise.json", ScmlRecord.FileNameFor("a.b.scml"));
    }

    [Fact]
    public void Match_CountsAnimationsWhoseFingerprintIsUnchanged()
    {
        var project = Base();
        var record = RecordOf(project);
        Assert.Equal(new ScmlRecordMatch(2, 2), record.Match(project));

        var edited = EditAnimAt(project, 1, a => a with { Mainline = [.. a.Mainline, MKey(1, 50)] });
        Assert.Equal(new ScmlRecordMatch(1, 2), record.Match(edited));

        var added = project with
        {
            Entities =
            [
                project.Entities[0] with
                {
                    Animations =
                    [
                        .. project.Entities[0].Animations,
                        Clip(2, "new", 100, true, [MKey(0, 0, Ref(0, 0, 0))], Line(0, "n", TKey(0, 0, Obj(0, 0)))),
                    ],
                },
            ],
        };
        Assert.Equal(new ScmlRecordMatch(2, 3), record.Match(added));

        var swapped = project with
        {
            Entities =
            [
                project.Entities[0] with
                {
                    Animations =
                    [
                        project.Entities[0].Animations[0] with
                        {
                            Id = 1,
                        },
                        project.Entities[0].Animations[1] with
                        {
                            Id = 0,
                        },
                    ],
                },
            ],
        };
        Assert.Equal(new ScmlRecordMatch(0, 2), record.Match(swapped));
    }

    [Fact]
    public void WithProject_RecomputesEveryFingerprintAndDropsMissingAnimations()
    {
        var project = Base();
        var record = RecordOf(project);
        var renamed = EditFile(project, 0, f => f with { Name = "a/a-0.2.png" });
        Assert.Equal(new ScmlRecordMatch(1, 2), record.Match(renamed));

        var updated = record.WithProject(renamed);

        Assert.Equal(new ScmlRecordMatch(2, 2), updated.Match(renamed));
        Assert.Equal(new ScmlRecordMatch(1, 2), record.Match(renamed));
        Assert.Equal(("wilson", "aa", "bb"), (updated.BuildName, updated.AnimBinHash, updated.AtlasHash));
        Assert.Equal(record.Entities[0].Animations[0].Frames[0].Events, updated.Entities[0].Animations[0].Frames[0].Events);

        var smaller = renamed with { Entities = [renamed.Entities[0] with { Animations = [renamed.Entities[0].Animations[0]] }] };
        var dropped = record.WithProject(smaller);
        Assert.Equal(new[] { 0 }, dropped.Entities[0].Animations.Select(a => a.Id).ToArray());
    }

    [Fact]
    public void RestoreSummary_TextMatchesTheSpecSentences()
    {
        Assert.Equal(
            "12 of 14 animations restored; 2 changed in Spriter since the export and compile like Klei's compiler.",
            new ScmlRestoreSummary(12, 14).Text
        );
        Assert.Equal("14 of 14 animations restored.", new ScmlRestoreSummary(14, 14).Text);
    }
}
