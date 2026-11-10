namespace Darkraise.Tests.Games.DontStarve.Anim.Scml;

using System.Text;
using Darkraise.Games.DontStarve.Anim.Scml;

public class ScmlReaderTests
{
    private const string Full = """
<?xml version="1.0" encoding="UTF-8"?>
<spriter_data scml_version="1.0" generator="BrashMonkey Spriter" generator_version="r11">
	<folder id="2" name="/hat">
		<file id="0" name="hat/hat-0.png" width="40" height="30" pivot_x="0.25" pivot_y="0.75" />
		<file id="3" name="hat/hat-3.png" width="8" height="9" offset_x="5" offset_y="-6" />
	</folder>
	<folder id="5">
		<file id="1" name="x.png" />
	</folder>
	<entity id="1" name="wilson">
		<animation id="4" name="idle" length="500" interval="100">
			<mainline>
				<key id="0">
					<bone_ref id="0" timeline="1" key="0" />
					<bone_ref id="1" parent="0" timeline="2" key="0" />
					<object_ref id="0" parent="1" timeline="0" key="0" z_index="3" />
				</key>
				<key id="1" time="250">
					<object_ref id="0" timeline="0" key="1" z_index="-2" />
				</key>
			</mainline>
			<timeline id="0" name="hat_0">
				<key id="0" spin="0" curve_type="instant">
					<object folder="2" file="3" x="1.5" y="-2" pivot_x="0.5" pivot_y="0.25" angle="90" scale_x="2" scale_y="-1" a="0.5" />
				</key>
				<key id="1" time="250">
					<object folder="2" file="0" />
				</key>
			</timeline>
			<timeline id="1" name="root" object_type="bone">
				<key id="0">
					<bone x="3" y="4" angle="45" scale_x="1.5" scale_y="0.5" />
				</key>
			</timeline>
			<timeline id="2" object_type="bone">
				<key id="0" time="10" spin="-1">
					<bone />
				</key>
			</timeline>
		</animation>
		<animation id="5" name="still" length="100" looping="false" />
		<animation id="6" name="odd" length="100" looping="True" />
	</entity>
</spriter_data>
""";

    private static ScmlProject Read(string xml, string name = "herta.scml") =>
        ScmlReader.Read(new MemoryStream(new UTF8Encoding(false).GetBytes(xml)), name);

    private static string Refusal(string xml, string name = "herta.scml") =>
        Assert.Throws<ScmlFormatException>(() => Read(xml, name)).Message;

    private static string Doc(
        string animationBody,
        string folder =
            "\t<folder id=\"0\" name=\"a\">\n\t\t<file id=\"0\" name=\"a/a-0.png\" width=\"4\" height=\"3\" />\n\t</folder>\n"
    ) =>
        "<spriter_data>\n"
        + folder
        + "\t<entity id=\"0\" name=\"e\">\n\t\t<animation id=\"0\" name=\"idle\" length=\"100\">\n"
        + animationBody
        + "\t\t</animation>\n\t</entity>\n</spriter_data>\n";

    private static string Tl(string objectXml, string attributes = "") =>
        "\t\t\t<timeline id=\"0\" name=\"t\""
        + attributes
        + ">\n\t\t\t\t<key id=\"0\" time=\"0\">\n\t\t\t\t\t"
        + objectXml
        + "\n\t\t\t\t</key>\n\t\t\t</timeline>\n";

    private static int Line(string xml, string fragment)
    {
        int at = xml.IndexOf(fragment, StringComparison.Ordinal);
        Assert.True(at >= 0, fragment);
        return xml.Take(at).Count(c => c == '\n') + 1;
    }

    // The reader reports the column of the first character of the element's name, which is one after the '<'.
    private static int Column(string xml, string fragment)
    {
        int at = xml.IndexOf(fragment, StringComparison.Ordinal);
        int lineStart = at == 0 ? 0 : xml.LastIndexOf('\n', at - 1) + 1;
        return at - lineStart + 2;
    }

    [Fact]
    public void Read_MapsEveryFieldAndAppliesKleisDefaults()
    {
        var p = Read(Full);

        Assert.Equal("r11", p.GeneratorVersion);
        Assert.Equal(2, p.Folders.Count);
        var hat = p.Folders[0];
        Assert.Equal((2, "/hat"), (hat.Id, hat.Name));
        Assert.Equal(
            new[]
            {
                new ScmlFile(0, "hat/hat-0.png", 40, 30, 0.25f, 0.75f, 0, 0),
                new ScmlFile(3, "hat/hat-3.png", 8, 9, 0f, 0f, 5, -6),
            },
            hat.Files
        );
        Assert.Equal((5, ""), (p.Folders[1].Id, p.Folders[1].Name));
        Assert.Equal(new[] { new ScmlFile(1, "x.png", 0, 0, 0f, 0f, 0, 0) }, p.Folders[1].Files);

        var entity = Assert.Single(p.Entities);
        Assert.Equal((1, "wilson"), (entity.Id, entity.Name));
        Assert.Equal(3, entity.Animations.Count);
        var idle = entity.Animations[0];
        Assert.Equal((4, "idle", 500, true, (int?)100), (idle.Id, idle.Name, idle.Length, idle.Looping, idle.Interval));
        Assert.Equal(2, idle.Mainline.Count);
        var first = idle.Mainline[0];
        Assert.Equal((0, 0), (first.Id, first.Time));
        Assert.Equal(new[] { new ScmlBoneRef(0, -1, 1, 0), new ScmlBoneRef(1, 0, 2, 0) }, first.Bones);
        Assert.Equal(new[] { new ScmlObjectRef(0, 1, 0, 0, 3) }, first.Objects);
        var second = idle.Mainline[1];
        Assert.Equal((1, 250), (second.Id, second.Time));
        Assert.Empty(second.Bones);
        Assert.Equal(new[] { new ScmlObjectRef(0, -1, 0, 1, -2) }, second.Objects);

        Assert.Equal(3, idle.Timelines.Count);
        var hatTimeline = idle.Timelines[0];
        Assert.Equal((0, "hat_0", "sprite"), (hatTimeline.Id, hatTimeline.Name, hatTimeline.ObjectType));
        Assert.Equal(
            new[]
            {
                new ScmlTimelineKey(0, 0, 0, new ScmlObject(2, 3, 1.5f, -2f, 0.5f, 0.25f, 90f, 2f, -1f, 0.5f), null),
                new ScmlTimelineKey(1, 250, 1, new ScmlObject(2, 0, null, null, null, null, 0f, 1f, 1f, 1f), null),
            },
            hatTimeline.Keys
        );
        var root = idle.Timelines[1];
        Assert.Equal((1, "root", "bone"), (root.Id, root.Name, root.ObjectType));
        Assert.Equal(new[] { new ScmlTimelineKey(0, 0, 1, null, new ScmlBone(3f, 4f, 45f, 1.5f, 0.5f)) }, root.Keys);
        var unnamed = idle.Timelines[2];
        Assert.Null(unnamed.Name);
        Assert.Equal(new[] { new ScmlTimelineKey(0, 10, -1, null, new ScmlBone(0f, 0f, 0f, 1f, 1f)) }, unnamed.Keys);

        var still = entity.Animations[1];
        Assert.Equal((5, "still", 100, false, (int?)null), (still.Id, still.Name, still.Length, still.Looping, still.Interval));
        Assert.Empty(still.Mainline);
        Assert.Empty(still.Timelines);
        Assert.False(entity.Animations[2].Looping); // Klei compares the attribute with "true" exactly
    }

    [Fact]
    public void Read_KeepsDocumentOrderAndDuplicates_SortsNothing()
    {
        string xml =
            "<spriter_data>\n<folder id=\"9\"><file id=\"1\" name=\"a.png\" /><file id=\"1\" name=\"b.png\" /></folder>\n<folder id=\"3\"><file id=\"0\" name=\"c.png\" /></folder>\n</spriter_data>";

        var p = Read(xml);

        Assert.Equal(new[] { 9, 3 }, p.Folders.Select(f => f.Id));
        Assert.Equal(new[] { "a.png", "b.png" }, p.Folders[0].Files.Select(f => f.Name));
    }

    public static TheoryData<string, string, string> Refusals =>
        new()
        {
            {
                Doc("\t\t\t<mainline>\n\t\t\t\t<key id=\"0\" time=\"abc\" />\n\t\t\t</mainline>\n"),
                "<key id=\"0\" time=\"abc\" />",
                "the key's time 'abc' is not a whole number"
            },
            {
                Doc("\t\t\t<mainline>\n\t\t\t\t<key id=\"0\" time=\"0\" />\n\t\t\t\t<key id=\"1\" />\n\t\t\t</mainline>\n"),
                "<key id=\"1\" />",
                "the key has no time"
            },
            {
                Doc("\t\t\t<timeline id=\"0\" name=\"t\">\n\t\t\t\t<key id=\"0\" time=\"0\" />\n\t\t\t</timeline>\n"),
                "<key id=\"0\" time=\"0\" />",
                "the key has no object"
            },
            {
                Doc(
                    "\t\t\t<timeline id=\"0\" name=\"t\" object_type=\"bone\">\n\t\t\t\t<key id=\"0\" time=\"0\" />\n\t\t\t</timeline>\n"
                ),
                "<key id=\"0\" time=\"0\" />",
                "the key has no bone"
            },
            {
                Doc(Tl("<object folder=\"0\" file=\"0\" x=\"1.2.3\" />")),
                "<object folder=\"0\" file=\"0\" x=\"1.2.3\" />",
                "the object's x '1.2.3' is not a number"
            },
            {
                Doc(Tl("<object folder=\"0\" file=\"0\" x=\"NaN\" />")),
                "<object folder=\"0\" file=\"0\" x=\"NaN\" />",
                "the object's x 'NaN' is not a number"
            },
            {
                Doc(Tl("<object folder=\"7\" file=\"0\" />")),
                "<object folder=\"7\" file=\"0\" />",
                "the object names folder 7, which the project does not have"
            },
            {
                Doc(Tl("<object folder=\"0\" file=\"9\" />")),
                "<object folder=\"0\" file=\"9\" />",
                "the object names file 9 of folder 0, which the folder does not have"
            },
            {
                Doc("", "\t<folder id=\"0\" name=\"a\">\n\t\t<file id=\"0\" name=\"a/a-0.png\" width=\"wide\" />\n\t</folder>\n"),
                "<file id=\"0\" name=\"a/a-0.png\" width=\"wide\" />",
                "the file's width 'wide' is not a whole number"
            },
            { "<project />", "<project />", "the root element is not spriter_data" },
        };

    [Theory]
    [MemberData(nameof(Refusals))]
    public void Read_RefusesWithTheFileLineAndColumn(string xml, string fragment, string what) =>
        Assert.Equal($"herta.scml line {Line(xml, fragment)}, column {Column(xml, fragment)}: {what}.", Refusal(xml));

    [Fact]
    public void Read_RefusesMalformedXmlWithLineAndColumn_NotAsADtd()
    {
        string pattern = @"^herta\.scml line \d+, column \d+: .+\.$";

        string unterminated = Refusal("<spriter_data>\n<folder id=\"0\"\n</spriter_data>");
        string empty = Refusal("");

        Assert.Matches(pattern, unterminated);
        Assert.Matches(pattern, empty);
        Assert.DoesNotContain("DTD", empty, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("<!DOCTYPE spriter_data [ <!ENTITY x \"boom\"> ]>\n<spriter_data>&x;</spriter_data>")]
    [InlineData(
        "<!DOCTYPE spriter_data [ <!ENTITY x SYSTEM \"file:///c:/windows/win.ini\"> ]>\n<spriter_data>&x;</spriter_data>"
    )]
    [InlineData("<?xml version=\"1.0\"?>\n<!DOCTYPE spriter_data>\n<spriter_data />")]
    public void Read_RefusesAnyDtd(string xml) => Assert.Equal("herta.scml uses a DTD, which is not allowed.", Refusal(xml));

    [Fact]
    public void Read_RefusesAFileOver64MiB_WithoutReadingIt()
    {
        var ex = Assert.Throws<ScmlFormatException>(() =>
            ScmlReader.Read(new SizedStream(ScmlReader.MaxBytes + 1), "herta.scml")
        );

        Assert.Equal("herta.scml is larger than 64 MB.", ex.Message);
    }

    [Fact]
    public void Read_StopsAnEndlessStreamAtTheLimit()
    {
        var stream = new EndlessStream();

        var ex = Assert.Throws<ScmlFormatException>(() => ScmlReader.Read(stream, "herta.scml"));

        Assert.Equal("herta.scml is larger than 64 MB.", ex.Message);
        Assert.InRange(stream.Served, ScmlReader.MaxBytes + 1, ScmlReader.MaxBytes + 1_048_576);
    }

    [Fact]
    public void Fixtures_WriteTheProjectAndSizedOpaquePngs_ThatTheReaderLoadsFromDisk()
    {
        string dir = DstCorpus.TempDir("scml-fixture");

        string scml = ScmlFixtures.Write(dir, Full, ("hat/hat-0.png", 40, 30), ("x.png", 3, 2));

        using var stream = File.OpenRead(scml);
        var p = ScmlReader.Read(stream, Path.GetFileName(scml));
        Assert.Equal(2, p.Folders.Count);
        var first = Darkraise.Imaging.Testing.Png.Decode(Path.Combine(dir, "hat", "hat-0.png"));
        Assert.Equal((40, 30), (first.Width, first.Height));
        Assert.Equal(
            (255, 60, 200, 255),
            (first.SampleAt(0, 0, 0), first.SampleAt(0, 0, 1), first.SampleAt(0, 0, 2), first.SampleAt(0, 0, 3))
        );
        var second = Darkraise.Imaging.Testing.Png.Decode(Path.Combine(dir, "x.png"));
        Assert.Equal((3, 2), (second.Width, second.Height));
        Assert.Equal(
            (225, 80, 200, 255),
            (second.SampleAt(2, 1, 0), second.SampleAt(2, 1, 1), second.SampleAt(2, 1, 2), second.SampleAt(2, 1, 3))
        );
    }

    private sealed class SizedStream(long length) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position
        {
            get => 0;
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) =>
            throw new InvalidOperationException("an oversized file must be refused without reading it");

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class EndlessStream : Stream
    {
        private static readonly byte[] Prefix = Encoding.ASCII.GetBytes("<spriter_data><!--");

        public long Served { get; private set; }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            for (int i = 0; i < count; i++)
                buffer[offset + i] = Served + i < Prefix.Length ? Prefix[Served + i] : (byte)'a';
            Served += count;
            return count;
        }

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
