namespace Darkraise.Audio.Encoders;

/// <summary>Finds where a sound begins so suddenly that the noise of a long window would be heard before it.</summary>
internal sealed class SoundAttacks
{
    private const int Parts = 8;

    private float _sample;
    private float _high;
    private float _mean;

    /// <summary>Gives a bit for each eighth of the next block that has an attack.</summary>
    internal int Find(ReadOnlySpan<float> block)
    {
        const float Sudden = 10,
            Least = 1e-6f,
            Memory = .7f;
        int marks = 0,
            length = block.Length / Parts;
        for (int part = 0; part < Parts; part++)
        {
            float energy = 0;
            foreach (float sample in block.Slice(part * length, length))
            {
                _high = .7548f * (sample - _sample) + .5095f * _high;
                _sample = sample;
                energy += _high * _high;
            }

            energy /= length;
            if (energy > Least && energy > Sudden * _mean)
                marks |= 1 << part;
            _mean = Memory * _mean + (1 - Memory) * energy;
        }

        return marks;
    }
}
