using Darkraise.Imaging;
using Darkraise.Inference.Files;

namespace Darkraise.Tests.Inference.Files;

public sealed class ProtobufReaderTests
{
    // Written by hand from the wire format: a varint of 300, a double, a text, a float, -2 as int64 and true.
    private static readonly byte[] Message = Convert.FromHexString(
        "08AC02" + "11000000000000F83F" + "1A06D0B9D0B92121" + "250000A0C0" + "28FEFFFFFFFFFFFFFFFF01" + "3001"
    );

    [Fact]
    public void ReadField_GivesEveryValue()
    {
        ProtobufReader reader = new(Message);

        Assert.True(reader.ReadField());
        Assert.Equal((1, ProtobufWireType.Varint), (reader.Field, reader.WireType));
        Assert.Equal(300, reader.ReadInt32());
        Assert.True(reader.ReadField());
        Assert.Equal(1.5, reader.ReadDouble());
        Assert.True(reader.ReadField());
        Assert.Equal("йй!!", reader.ReadString());
        Assert.True(reader.ReadField());
        Assert.Equal(-5f, reader.ReadSingle());
        Assert.True(reader.ReadField());
        Assert.Equal(-2, reader.ReadInt64());
        Assert.True(reader.ReadField());
        Assert.True(reader.ReadBoolean());
        Assert.False(reader.ReadField());
        Assert.False(reader.ReadField());
    }

    [Fact]
    public void ReadField_PassesOverWhatIsNotRead()
    {
        ProtobufReader reader = new(Message);
        List<int> fields = [];
        while (reader.ReadField())
            fields.Add(reader.Field);

        Assert.Equal([1, 2, 3, 4, 5, 6], fields);
        Assert.True(reader.AtEnd);
    }

    [Fact]
    public void ReadRawVarint_ReadsAPackedList()
    {
        ProtobufReader reader = new(Convert.FromHexString("0A0401AC0205"));
        Assert.True(reader.ReadField());
        ProtobufReader list = new(reader.ReadBytes());
        List<ulong> numbers = [];
        while (!list.AtEnd)
            numbers.Add(list.ReadRawVarint());

        Assert.Equal([1UL, 300UL, 5UL], numbers);
    }

    [Theory]
    [InlineData("0001", "0 is no field number")]
    [InlineData("8080808010", "536870912 is no field number")]
    [InlineData("0B", "unknown wire type 3")]
    [InlineData("0F", "unknown wire type 7")]
    [InlineData("08", "longer than the bytes that are left")]
    [InlineData("0880", "longer than the bytes that are left")]
    [InlineData("0D000000", "longer than the bytes that are left")]
    [InlineData("0900000000000000", "longer than the bytes that are left")]
    [InlineData("0A0401", "longer than the bytes that are left")]
    [InlineData("0AFFFFFFFFFFFFFFFFFF01", "longer than the bytes that are left")]
    [InlineData("08FFFFFFFFFFFFFFFFFF02", "more than 64 bits")]
    [InlineData("0880808080808080808080", "more than 64 bits")]
    public void DamagedData_IsMalformed(string hex, string reason)
    {
        MalformedFileException e = Assert.Throws<MalformedFileException>(() => ReadAll(Convert.FromHexString(hex)));

        Assert.Contains(reason, e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void EveryCutMessage_IsMalformedOrEndsBetweenTwoFields()
    {
        int[] ends = [0, 3, 12, 20, 25, 36, 38];
        for (int length = 0; length <= Message.Length; length++)
        {
            byte[] cut = Message[..length];
            if (ends.Contains(length))
                ReadAll(cut);
            else
                Assert.Throws<MalformedFileException>(() => ReadAll(cut));
        }
    }

    [Fact]
    public void AValueOfAnotherKind_IsMalformed()
    {
        Assert.Throws<MalformedFileException>(() => First(Message, (ref ProtobufReader r) => r.ReadBytes()));
        Assert.Throws<MalformedFileException>(() => First(Message, (ref ProtobufReader r) => r.ReadSingle()));
        Assert.Throws<MalformedFileException>(() =>
            First(Convert.FromHexString("088080808010"), (ref ProtobufReader r) => r.ReadInt32())
        );
        Assert.Throws<MalformedFileException>(() =>
            First(Convert.FromHexString("0A02C328"), (ref ProtobufReader r) => r.ReadString())
        );
        Assert.Throws<InvalidOperationException>(() => First(Message, (ref ProtobufReader r) =>
            {
                r.ReadInt32();
                r.ReadInt32();
            }));
    }

    private delegate void Reading(ref ProtobufReader reader);

    private static void ReadAll(byte[] message)
    {
        ProtobufReader reader = new(message);
        while (reader.ReadField()) { }
    }

    private static void First(byte[] message, Reading read)
    {
        ProtobufReader reader = new(message);
        reader.ReadField();
        read(ref reader);
    }
}
