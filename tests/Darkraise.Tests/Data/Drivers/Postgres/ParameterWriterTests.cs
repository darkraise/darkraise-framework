using System.Buffers.Binary;
using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;
using Darkraise.Data.Drivers.Postgres.Protocol;

namespace Darkraise.Tests.Data.Drivers.Postgres;

public sealed class ParameterWriterTests
{
    [Fact]
    public void AddNull_sends_type_zero()
    {
        var parameters = new PostgresParameterWriter(new DatabaseLimits());
        parameters.AddNull();
        parameters.Add(5);

        Span<uint> types = stackalloc uint[2];
        parameters.WriteTypes(types);
        Assert.Equal([0u, 23u], types.ToArray());

        using var writer = new MessageWriter();
        writer.BeginBind("", "", [1], 2);
        parameters.WriteValues(writer);
        writer.EndBind([1]);

        // 'B', length, two empty names, one format code, the parameter count, then each value's length and bytes.
        ReadOnlySpan<byte> bind = writer.Written.Span;
        const int firstValue = 1 + 4 + 1 + 1 + 2 + 2 + 2;
        Assert.Equal(-1, BinaryPrimitives.ReadInt32BigEndian(bind[firstValue..]));
        Assert.Equal(4, BinaryPrimitives.ReadInt32BigEndian(bind[(firstValue + 4)..]));
        Assert.Equal(5, BinaryPrimitives.ReadInt32BigEndian(bind[(firstValue + 8)..]));

        var log = new StringBuilder();
        parameters.AppendForLog(log);
        Assert.Equal("$1=NULL, $2=5", log.ToString());
    }
}
