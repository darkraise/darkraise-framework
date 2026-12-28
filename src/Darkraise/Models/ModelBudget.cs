namespace Darkraise.Models;

/// <summary>What one read has used of its <see cref="ModelLimits"/>; each charge comes before the allocation it sizes.</summary>
internal sealed class ModelBudget(ModelLimits limits)
{
    private long _primitives;
    private long _vertices;
    private long _indices;
    private long _bufferBytes;
    private long _imageBytes;
    private long _materials;

    public ModelLimits Limits => limits;

    public static void Check(long count, long maximum, string what)
    {
        if (count > maximum)
            throw new ModelLimitExceededException($"The model has {count} {what}; the limit is {maximum}.");
    }

    public void Primitives(long count) => Charge(ref _primitives, count, limits.MaxPrimitives, "primitives");

    public void Vertices(long count) => Charge(ref _vertices, count, limits.MaxVertices, "vertices");

    public void Indices(long count) => Charge(ref _indices, count, limits.MaxIndices, "indices");

    public void Materials(long count) => Charge(ref _materials, count, limits.MaxMaterials, "materials");

    public void BufferBytes(long count)
    {
        Check(count, System.Array.MaxLength, "bytes in one buffer");
        Charge(ref _bufferBytes, count, limits.MaxBufferBytes, "buffer bytes");
    }

    public void ImageBytes(long count)
    {
        Check(count, System.Array.MaxLength, "bytes in one image");
        Charge(ref _imageBytes, count, limits.MaxImageBytes, "image bytes");
    }

    private static void Charge(ref long used, long count, long maximum, string what)
    {
        used += count;
        Check(used, maximum, what);
    }
}
