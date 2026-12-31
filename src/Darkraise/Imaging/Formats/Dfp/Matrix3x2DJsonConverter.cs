using System.Text.Json;
using System.Text.Json.Serialization;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats.Dfp;

// FILE-FORMAT decision (Stage 5 T7): an affine transform serializes as a compact 6-element JSON array
// [M11, M12, M21, M22, Tx, Ty] — matching the double[6] shape DfpPlacedDto.Transform already uses, so
// every affine in a .dfp has one wire representation. Manual (reflection-free) so it stays AOT-safe, and
// registered on DfpJsonContext's options rather than annotating the Primitives type (which stays serializer-
// agnostic). The element order is the Matrix3x2D constructor order and is part of the format.
internal sealed class Matrix3x2DJsonConverter : JsonConverter<Matrix3x2D>
{
    public override Matrix3x2D Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.StartArray)
            throw new JsonException("Matrix3x2D must be a 6-element array [M11,M12,M21,M22,Tx,Ty].");

        Span<double> v = stackalloc double[6];
        for (int i = 0; i < 6; i++)
        {
            if (!reader.Read() || reader.TokenType != JsonTokenType.Number)
                throw new JsonException("Matrix3x2D array must hold exactly 6 numbers.");
            v[i] = reader.GetDouble();
            if (!double.IsFinite(v[i]))
                throw new JsonException("Matrix3x2D holds a value that is not a finite number.");
        }
        if (!reader.Read() || reader.TokenType != JsonTokenType.EndArray)
            throw new JsonException("Matrix3x2D array must hold exactly 6 numbers.");

        return new Matrix3x2D(v[0], v[1], v[2], v[3], v[4], v[5]);
    }

    public override void Write(Utf8JsonWriter writer, Matrix3x2D value, JsonSerializerOptions options)
    {
        writer.WriteStartArray();
        writer.WriteNumberValue(value.M11);
        writer.WriteNumberValue(value.M12);
        writer.WriteNumberValue(value.M21);
        writer.WriteNumberValue(value.M22);
        writer.WriteNumberValue(value.Tx);
        writer.WriteNumberValue(value.Ty);
        writer.WriteEndArray();
    }
}
