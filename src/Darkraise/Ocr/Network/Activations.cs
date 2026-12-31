namespace Darkraise.Ocr.Network;

/// <summary>The functions behind the weights, from tables as Tesseract 5.5.0 has them.</summary>
internal static class Activations
{
    private const int TableSize = 4096;
    private const float Scale = 256;

    private static readonly float[] s_tanh = Table(Math.Tanh);
    private static readonly float[] s_logistic = Table(x => 1 / (1 + Math.Exp(-x)));

    internal static float Tanh(float x) => x < 0 ? -Find(s_tanh, -x) : Find(s_tanh, x);

    internal static void Tanh(Span<float> values)
    {
        for (int i = 0; i < values.Length; i++)
            values[i] = Tanh(values[i]);
    }

    internal static void Logistic(Span<float> values)
    {
        for (int i = 0; i < values.Length; i++)
            values[i] = values[i] < 0 ? 1 - Find(s_logistic, -values[i]) : Find(s_logistic, values[i]);
    }

    internal static void Clip(Span<float> values, float least, float most)
    {
        for (int i = 0; i < values.Length; i++)
            values[i] = Math.Clamp(values[i], least, most);
    }

    internal static void Softmax(Span<float> values)
    {
        // No term is so small that it is none.
        const float Least = -86;
        float highest = float.NegativeInfinity;
        foreach (float value in values)
            highest = Math.Max(highest, value);
        float total = 0;
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = MathF.Exp(Math.Clamp(values[i] - highest, Least, 0));
            total += values[i];
        }

        if (total > 0)
        {
            for (int i = 0; i < values.Length; i++)
                values[i] /= total;
        }
    }

    private static float Find(float[] table, float x)
    {
        x *= Scale;
        // Written so that what is no number is one as well.
        if (!(x < TableSize - 1))
            return 1;
        int index = (int)x;
        float low = table[index];
        return low + (table[index + 1] - low) * (x - index);
    }

    private static float[] Table(Func<double, double> function)
    {
        var table = new float[TableSize];
        for (int i = 0; i < table.Length; i++)
            table[i] = (float)function(i / (double)Scale);
        return table;
    }
}
