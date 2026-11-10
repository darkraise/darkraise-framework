namespace Darkraise.Tests.Games.DontStarve.Anim.Scml;

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Darkraise.Games.DontStarve.Anim.Scml;

public class ScmlWriterTests
{
    private static ScmlProject Sample() =>
        new(
            "b5",
            [new ScmlFolder(0, "a", [new ScmlFile(0, "a/a-0.png", 4, 3, 0.5f, 0.25f, 0, 0)])],
            [
                new ScmlEntity(
                    0,
                    "e",
                    [
                        new ScmlAnimation(
                            0,
                            "idle",
                            226,
                            false,
                            25,
                            [
                                new ScmlMainlineKey(0, 0, [new ScmlBoneRef(0, -1, 1, 0)], [new ScmlObjectRef(0, -1, 0, 0, 0)]),
                                new ScmlMainlineKey(1, 25, [], [new ScmlObjectRef(0, 1, 0, 1, 0)]),
                            ],
                            [
                                new ScmlTimeline(
                                    0,
                                    "a_0_a",
                                    "sprite",
                                    [
                                        new ScmlTimelineKey(
                                            0,
                                            0,
                                            1,
                                            new ScmlObject(0, 0, 1.5f, -2f, 0.5f, 0.25f, 90f, 1f, -1f, 1f),
                                            null
                                        ),
                                        new ScmlTimelineKey(
                                            1,
                                            25,
                                            1,
                                            new ScmlObject(0, 0, null, null, null, null, 0f, 1f, 1f, 0f),
                                            null
                                        ),
                                    ]
                                ),
                                new ScmlTimeline(
                                    1,
                                    "root",
                                    "bone",
                                    [new ScmlTimelineKey(0, 0, 1, null, new ScmlBone(3f, 4f, 45f, 1.5f, 0.5f))]
                                ),
                            ]
                        ),
                    ]
                ),
            ]
        );

    private static ScmlProject WithX(float x) =>
        new(
            "b5",
            [new ScmlFolder(0, "a", [new ScmlFile(0, "a/a-0.png", 4, 3, 0.5f, 0.5f, 0, 0)])],
            [
                new ScmlEntity(
                    0,
                    "e",
                    [
                        new ScmlAnimation(
                            0,
                            "i",
                            100,
                            true,
                            null,
                            [],
                            [
                                new ScmlTimeline(
                                    0,
                                    "t",
                                    "sprite",
                                    [new ScmlTimelineKey(0, 0, 1, new ScmlObject(0, 0, x, 0f, null, null, 0f, 1f, 1f, 1f), null)]
                                ),
                            ]
                        ),
                    ]
                ),
            ]
        );

    private static byte[] WriteBytes(ScmlProject project)
    {
        using var ms = new MemoryStream();
        ScmlWriter.Write(ms, project);
        return ms.ToArray();
    }

    private static string WriteText(ScmlProject project) => Encoding.UTF8.GetString(WriteBytes(project));

    private const string Golden = """
<?xml version="1.0" encoding="UTF-8"?>
<spriter_data scml_version="1.0" generator="BrashMonkey Spriter" generator_version="b5">
	<folder id="0" name="a">
		<file id="0" name="a/a-0.png" width="4" height="3" pivot_x="0.5" pivot_y="0.25" />
	</folder>
	<entity id="0" name="e">
		<animation id="0" name="idle" length="226" interval="25" looping="false">
			<mainline>
				<key id="0" time="0">
					<bone_ref id="0" timeline="1" key="0" />
					<object_ref id="0" timeline="0" key="0" z_index="0" />
				</key>
				<key id="1" time="25">
					<object_ref id="0" parent="1" timeline="0" key="1" z_index="0" />
				</key>
			</mainline>
			<timeline id="0" name="a_0_a">
				<key id="0" time="0" spin="1">
					<object folder="0" file="0" x="1.5" y="-2" pivot_x="0.5" pivot_y="0.25" angle="90" scale_x="1" scale_y="-1" a="1" />
				</key>
				<key id="1" time="25" spin="1">
					<object folder="0" file="0" angle="0" scale_x="1" scale_y="1" a="0" />
				</key>
			</timeline>
			<timeline id="1" name="root" object_type="bone">
				<key id="0" time="0" spin="1">
					<bone x="3" y="4" angle="45" scale_x="1.5" scale_y="0.5" />
				</key>
			</timeline>
		</animation>
	</entity>
</spriter_data>

""";

    [Fact]
    public void Write_ProducesKraneHeaderTabsAndOmitsNullAttributes_WithoutAByteOrderMark()
    {
        byte[] bytes = WriteBytes(Sample());

        Assert.Equal((byte)'<', bytes[0]);
        Assert.Equal(Golden.ReplaceLineEndings("\n"), Encoding.UTF8.GetString(bytes));
    }

    [Fact]
    public void Write_PrintsFloatsInRoundTripForm()
    {
        foreach (float value in new[] { 0.1f, 1f / 3f, 123456.79f, 1e-7f, -2.5e10f, 16777216f })
        {
            var match = Regex.Match(WriteText(WithX(value)), @"<object [^>]* x=""([^""]*)""");

            Assert.True(match.Success);
            Assert.Equal(value.ToString("R", CultureInfo.InvariantCulture), match.Groups[1].Value);
            Assert.Equal(value, float.Parse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture));
        }
    }

    [Fact]
    public void Write_ThenRead_GivesTheSameProjectAndTheSameText()
    {
        string first = WriteText(Sample());

        var again = ScmlReader.Read(new MemoryStream(Encoding.UTF8.GetBytes(first)), "s.scml");

        Assert.Equal(first, WriteText(again));
        Assert.Equal("b5", again.GeneratorVersion);
        var wanted = Sample().Entities[0].Animations[0];
        var got = again.Entities[0].Animations[0];
        Assert.False(got.Looping);
        Assert.Equal(25, got.Interval);
        Assert.Equal(wanted.Timelines[0].Keys, got.Timelines[0].Keys);
        Assert.Equal(wanted.Timelines[1].Keys, got.Timelines[1].Keys);
        Assert.Equal(wanted.Mainline[0].Bones, got.Mainline[0].Bones);
        Assert.Equal(wanted.Mainline[1].Objects, got.Mainline[1].Objects);
    }
}
