namespace Darkraise.Helpers;

public static class ByteArrayHelpers
{
    public static byte[] Concat(byte[] first, byte[] second)
    {
        byte[] result = new byte[first.Length + second.Length];
        Buffer.BlockCopy(first, 0, result, 0, first.Length);
        Buffer.BlockCopy(second, 0, result, first.Length, second.Length);

        return result;
    }

    public static byte[] SkipLeft(byte[] array, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, array.Length);
        byte[] result = new byte[array.Length - count];
        Buffer.BlockCopy(array, count, result, 0, result.Length);

        return result;
    }

    public static byte[] SkipRight(byte[] array, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, array.Length);
        byte[] result = new byte[array.Length - count];
        Buffer.BlockCopy(array, 0, result, 0, result.Length);

        return result;
    }

    public static byte[] TakeLeft(byte[] array, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, array.Length);
        byte[] result = new byte[count];
        Buffer.BlockCopy(array, 0, result, 0, result.Length);

        return result;
    }

    public static byte[] TakeRight(byte[] array, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, array.Length);
        byte[] result = new byte[count];
        Buffer.BlockCopy(array, array.Length - count, result, 0, result.Length);

        return result;
    }
}
