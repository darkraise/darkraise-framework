namespace Darkraise.Ocr.Network;

/// <summary>
/// A layer with a memory, which goes along each row: what it gives for a place depends on all places before it. After
/// <c>LSTM</c> of Tesseract 5.5.0, in one dimension.
/// </summary>
/// <param name="inputs">How many features it takes.</param>
/// <param name="gates">The weights of the new values and of the gates that let in, keep and let out, in this order.</param>
/// <param name="isSummary">Whether only the end of each row counts.</param>
internal sealed class Lstm(int inputs, WeightMatrix[] gates, bool isSummary) : Layer
{
    private const float MostState = 100;

    private readonly int _states = gates[0].Outputs;

    internal override int Inputs => inputs;

    internal override int Outputs => _states;

    internal override FeatureMap Run(FeatureMap input, NetworkRun run)
    {
        var output = run.Create(input.IsBytes, input.Height, isSummary ? 1 : input.Width, _states);
        // One place: what comes in, and behind it what went out last.
        var source = run.Create(input.IsBytes, 1, 1, inputs + _states);
        float[] state = new float[_states],
            last = new float[_states],
            value = new float[_states],
            enter = new float[_states],
            keep = new float[_states],
            leave = new float[_states];
        for (int y = 0; y < input.Height; y++)
        {
            state.AsSpan().Clear();
            last.AsSpan().Clear();
            for (int x = 0; x < input.Width; x++)
            {
                if (x % PlacesPerCheck == 0)
                    run.CancellationToken.ThrowIfCancellationRequested();
                int place = y * input.Width + x;
                source.Copy(0, 0, input, place);
                source.Write(0, inputs, last);
                gates[0].Multiply(source, 0, value);
                gates[1].Multiply(source, 0, enter);
                gates[2].Multiply(source, 0, keep);
                gates[3].Multiply(source, 0, leave);
                Activations.Tanh(value);
                Activations.Logistic(enter);
                Activations.Logistic(keep);
                Activations.Logistic(leave);
                for (int i = 0; i < state.Length; i++)
                {
                    state[i] = Math.Clamp(state[i] * keep[i] + value[i] * enter[i], -MostState, MostState);
                    last[i] = Activations.Tanh(state[i]) * leave[i];
                }

                if (!isSummary)
                    output.Write(place, 0, last);
            }

            if (isSummary)
                output.Write(y, 0, last);
        }

        return output;
    }
}
