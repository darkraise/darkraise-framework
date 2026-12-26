using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Formats.Raw.Canon;
using Darkraise.Tests.Imaging.Formats.Raw.Cameras;
using RectI = Darkraise.Imaging.Primitives.RectI;

namespace Darkraise.Tests.Imaging.Formats.Raw.Canon;

public class CanonCameraTests
{
    private const ushort ColorData = 0x4001;

    [Theory]
    [InlineData(0x8000_0236u, "EOS DIGITAL REBEL XTi", "EOS 400D")]
    [InlineData(0x0000_0412u, "EOS Kiss M", "EOS M50")]
    [InlineData(0x8000_0496u, "EOS R5m2", "EOS R5 Mark II")]
    [InlineData(0x8000_0422u, "EOS REBEL T100", "EOS 3000D")]
    [InlineData(0x8000_0432u, "EOS REBEL T7", "EOS 1500D")]
    [InlineData(0u, "EOS R6m3", "EOS R6 Mark III")]
    [InlineData(0u, "EOS R7", "EOS R7")]
    public void A_model_has_one_name_whatever_its_market(uint id, string stated, string name) =>
        Assert.Equal(name, CanonModels.Name(id, stated));

    // Red, green, green and blue at the places of ExifTool's and LibRaw's layouts, of a table of the numbers of the places.
    [Theory]
    [InlineData(582, 0, 0x19, 0xA6)]
    [InlineData(653, 0, 0x22, 0x11E)]
    [InlineData(796, 1, 0x3F, 0xC4)]
    [InlineData(692, 3, 0x3F, 0xE7)]
    [InlineData(1227, 5, 0x3F, 0x2B4)]
    [InlineData(1250, 6, 0x3F, 0x2CB)]
    [InlineData(1346, 9, 0x3F, 0x2CF)]
    [InlineData(1273, 10, 0x3F, 0x1DF)]
    [InlineData(1312, 10, 0x3F, 0x1F8)]
    [InlineData(1506, 11, 0x3F, 0x2D8)]
    [InlineData(1560, 12, 0x3F, 0x30A)]
    [InlineData(1353, 14, 0x3F, 0x22C)]
    [InlineData(5120, 0xFFFC, 0x47, 0x14D)]
    [InlineData(5120, 0xFFFD, 0x47, 0x108)]
    [InlineData(1816, 18, 0x47, 0x318)]
    [InlineData(3656, 33, 0x55, 0x326)]
    [InlineData(3778, 48, 0x69, 0x27C)]
    [InlineData(3778, 66, 0x69, 0x290)]
    [InlineData(4528, 64, 0x69, 0x290)]
    public void Each_layout_of_the_colour_data_has_its_places(int length, int version, int gains, int black)
    {
        long[] data = [.. Enumerable.Range(0, length).Select(i => (long)i)];
        data[0] = version;

        CanonCamera camera = Read((ColorData, data));

        Assert.Equal([gains, gains + 1, gains + 3], camera.Gains);
        Assert.Equal([black, black + 1, black + 2, black + 3], camera.Black);
    }

    // A PowerShot's entry counts 5,120 bytes of numbers in the note's byte order. The multiples of 7 are their own places.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Colour_data_stored_as_bytes_has_the_layout_of_their_count(bool littleEndian)
    {
        const int Count = 5120;
        const int Undefined = 7;
        const int Data = 2 + 12;
        byte[] bytes = new byte[Data + Count];
        Write16(0, 1);
        Write16(2, ColorData);
        Write16(4, Undefined);
        Write16(littleEndian ? 6 : 8, Count);
        Write16(littleEndian ? 10 : 12, Data);
        for (int i = 0; i < Count / 2; i++)
            Write16(Data + i * 2, 7 * i);
        Write16(Data, 0xFFFC);
        MakerNote note = MakerNote.Open(
            CameraStream.Source(bytes),
            0,
            bytes.Length,
            0,
            littleEndian,
            "Canon",
            CameraStream.Context()
        )!;

        CanonCamera camera = CanonCamera.Read("PowerShot", note, null);

        Assert.Equal([497, 504, 518], camera.Gains);
        Assert.Equal([2331, 2338, 2345, 2352], camera.Black);

        void Write16(int at, int value)
        {
            bytes[at + (littleEndian ? 0 : 1)] = (byte)value;
            bytes[at + (littleEndian ? 1 : 0)] = (byte)(value >> 8);
        }
    }

    [Fact]
    public void A_black_of_zeros_gives_way_to_the_other_place()
    {
        long[] data = new long[1816];
        for (int i = 0; i < 4; i++)
            data[0x149 + i] = 500 + i;

        Assert.Equal([500, 501, 502, 503], Read((ColorData, data)).Black);
        Assert.Empty(Read((ColorData, new long[1816])).Black);
    }

    [Fact]
    public void Colour_data_of_an_unknown_length_states_the_gains_alone()
    {
        CanonCamera camera = Read((ColorData, [.. Enumerable.Range(0, 5000).Select(i => (long)i)]));

        Assert.Equal([0x3F, 0x40, 0x42], camera.Gains);
        Assert.Empty(camera.Black);
        Assert.Empty(camera.SmallRawGains);
    }

    [Fact]
    public void Several_shots_in_one_file_are_balanced()
    {
        CanonCamera camera = Read((0x4021, [70_000, 4]), (ColorData, [.. Enumerable.Repeat(9L, 1816)]));

        Assert.Equal([1, 1, 1], camera.Gains);
    }

    // The balance is number 7 of tag 4; each has 24 numbers in tag 0xA4.
    [Fact]
    public void The_EOS_1D_has_a_row_of_gains_for_each_balance()
    {
        long[] shot = new long[27];
        shot[7] = 2;
        long[] table = [.. Enumerable.Range(0, 576).Select(i => (long)i)];

        Assert.Equal([48, 49, 50], Read((4, shot), (0xA4, table)).Gains);
        shot[7] = 40;
        Assert.Empty(Read((4, shot), (0xA4, table)).Gains);
    }

    // Green, red, blue, green of 32 bits; balance 1 is in the second row of 32 bytes after eight.
    [Fact]
    public void The_PowerShot_G9_has_its_gains_in_bytes()
    {
        long[] shot = new long[27];
        shot[7] = 1;
        long[] table = [.. Enumerable.Range(0, 40).Select(i => 70_000L + i)];

        Assert.Equal([70_011, 70_010, 70_012], Read((4, shot), (0x29, table)).Gains);
    }

    [Fact]
    public void The_sensor_and_the_chosen_part_are_read_together()
    {
        // The EOS 250D's file of a square picture.
        CanonSensor? sensor = CanonSensor.Read([34, 6288, 4056, 1, 1, 276, 48, 6275, 4047], [1, 4000, 4000, 1000, 0]);

        Assert.Equal(new CanonSensor(6288, 4056, new RectI(276, 48, 6000, 4000), new RectI(1276, 48, 4000, 4000)), sensor);
        Assert.Null(CanonSensor.Read([34, 6288, 4056, 1, 1, 276, 48, 0, 0], []));
        Assert.Null(CanonSensor.Read([34, 6288, 4056], []));
    }

    // Numbers of 32 bits, which no camera writes there: a corner before the frame, a size that is negative as an int, and
    // borders past any frame.
    [Theory]
    [InlineData(5616, 3744, 0xFFFF_FFF6, 0xFFFF_FFF6, 5615, 3743)]
    [InlineData(5616, 3744, -10, -10, 5615, 3743)]
    [InlineData(0xFFFF_F868, 0xFFFF_FFD8, 0, 0, 1943, 39)]
    [InlineData(5616, 3744, 0, 0, 65_536, 3743)]
    [InlineData(0, 3744, 0, 0, 5615, 3743)]
    public void A_sensor_of_impossible_numbers_is_none(long width, long height, long left, long top, long right, long bottom) =>
        Assert.Null(CanonSensor.Read([34, width, height, 1, 1, left, top, right, bottom], []));

    [Theory]
    [InlineData("Firmware Version 1.0.7", 1_000_007)]
    [InlineData("Firmware Version 2.1.2", 2_001_002)]
    [InlineData("Firmware Version 1.1", 1_001_000)]
    [InlineData("none", 0)]
    public void The_firmware_is_a_number(string text, int version)
    {
        // Letters two by two as 16-bit numbers.
        text = text.PadRight(24, '\0');
        long[] letters = [.. Enumerable.Range(0, 12).Select(i => (long)(text[2 * i] | text[2 * i + 1] << 8))];

        Assert.Equal(version, Read((7, letters)).Firmware);
    }

    private static CanonCamera Read(params (ushort Tag, long[] Values)[] entries)
    {
        MakerNote note = CanonFiles.Note(entries);
        return CanonCamera.Read("EOS", note, null);
    }
}
