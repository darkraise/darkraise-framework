// Origin: https://pdfium.googlesource.com/pdfium/ (core/fpdfapi/page/cpdf_function.cpp, cpdf_sampledfunc.cpp, cpdf_expintfunc.cpp, cpdf_stitchfunc.cpp)
// Version: PDFium 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Color;

/// <summary>A function of a PDF file: numbers from numbers. Any number of threads may call one at once.</summary>
internal abstract class PdfFunction
{
    // What a file may ask for with a few bytes is bounded: PDF itself allows 32 inputs and outputs.
    private const int MaxValues = 256;
    private const int MaxDepth = 32;
    private const int BytesPerFunction = 256;

    private readonly float[] _domain;
    private readonly float[] _range;

    private protected PdfFunction(PdfDictionary dictionary, int outputs)
    {
        _domain = ReadNumbers(dictionary.GetArray("Domain")!, 2 * CountPairs(dictionary, "Domain"));
        _range = dictionary.GetArray("Range") is { } range ? ReadNumbers(range, 2 * CountPairs(dictionary, "Range")) : [];
        Outputs = outputs;
    }

    internal int Inputs => _domain.Length / 2;

    internal int Outputs { get; }

    /// <summary>About how many steps a call takes.</summary>
    internal abstract long Cost { get; }

    private protected ReadOnlySpan<float> Domain => _domain;

    private protected ReadOnlySpan<float> Range => _range;

    /// <summary>Reads a function; null when it is none, or says too little to be called.</summary>
    internal static PdfFunction? Read(PdfObject source, PdfWork work, long maxBytes, CancellationToken cancellationToken) =>
        Read(source, new FunctionSource(work, maxBytes, cancellationToken), 0);

    /// <summary>Calls the function.</summary>
    /// <param name="inputs">As many numbers as <see cref="Inputs"/>.</param>
    /// <param name="outputs">Room for <see cref="Outputs"/> numbers or more.</param>
    /// <returns>Whether it gives anything.</returns>
    internal bool Call(ReadOnlySpan<float> inputs, Span<float> outputs)
    {
        if (inputs.Length != Inputs || outputs.Length < Outputs)
            return false;
        Span<float> held = stackalloc float[inputs.Length];
        for (int i = 0; i < held.Length; i++)
        {
            float low = _domain[i * 2],
                high = _domain[(i * 2) + 1];
            if (!(low <= high))
                return false;
            held[i] = Clamp(inputs[i], low, high);
        }

        if (!Evaluate(held, outputs))
            return false;
        // Outputs past the range are held to 0, as they are in PDFium.
        for (int i = 0; _range.Length > 0 && i < Outputs; i++)
        {
            float low = (i * 2) + 1 < _range.Length ? _range[i * 2] : 0,
                high = (i * 2) + 1 < _range.Length ? _range[(i * 2) + 1] : 0;
            if (!(low <= high))
                return false;
            outputs[i] = Clamp(outputs[i], low, high);
        }

        return true;
    }

    private protected abstract bool Evaluate(ReadOnlySpan<float> inputs, Span<float> outputs);

    private protected static float Interpolate(float x, float low, float high, float first, float last)
    {
        float width = high - low;
        return width == 0 ? first : first + ((x - low) * (last - first) / width);
    }

    private protected static float[] ReadNumbers(PdfArray array, int count)
    {
        float[] numbers = new float[count];
        for (int i = 0; i < count; i++)
            numbers[i] = GetNumber(array, i);
        return numbers;
    }

    private static float GetNumber(PdfArray? array, int index) => (float)((array?[index] as PdfNumber)?.Value ?? 0);

    private static int CountPairs(PdfDictionary dictionary, string key) => (dictionary.GetArray(key)?.Count ?? 0) / 2;

    // What is not a number is held to the low end.
    private static float Clamp(float value, float low, float high) =>
        value > high ? high
        : value >= low ? value
        : low;

    private static PdfFunction? Read(PdfObject source, FunctionSource from, int depth)
    {
        var stream = source as PdfStream;
        if ((stream?.Dictionary ?? source as PdfDictionary) is not { } dictionary || depth > MaxDepth)
            return null;
        from.CancellationToken.ThrowIfCancellationRequested();
        from.Work.Charge(BytesPerFunction);
        int inputs = CountPairs(dictionary, "Domain"),
            outputs = CountPairs(dictionary, "Range");
        if (inputs is 0 or > MaxValues || outputs > MaxValues)
            return null;
        return dictionary.GetInt32("FunctionType", -1) switch
        {
            0 when stream is not null && outputs > 0 => Sampled.Read(stream, inputs, outputs, from),
            2 => Exponential.Read(dictionary, inputs, outputs),
            3 when inputs == 1 => Stitched.Read(dictionary, from, depth),
            4 when stream is not null && outputs > 0 => Calculator.Read(stream, outputs, from),
            _ => null,
        };
    }

    private readonly record struct FunctionSource(PdfWork Work, long MaxBytes, CancellationToken CancellationToken)
    {
        internal ReadOnlyMemory<byte> Decode(PdfStream stream) => stream.DecodeKnown(Work, MaxBytes, CancellationToken);
    }

    /// <summary>Numbers between those of a table.</summary>
    private sealed class Sampled : PdfFunction
    {
        private readonly ReadOnlyMemory<byte> _samples;
        private readonly int _bits;
        private readonly int[] _sizes;
        private readonly float[] _encode;
        private readonly float[] _decode;

        private Sampled(
            PdfDictionary dictionary,
            int outputs,
            ReadOnlyMemory<byte> samples,
            int bits,
            int[] sizes,
            float[] encode,
            float[] decode
        )
            : base(dictionary, outputs)
        {
            _samples = samples;
            _bits = bits;
            _sizes = sizes;
            _encode = encode;
            _decode = decode;
        }

        internal override long Cost => (long)Inputs * (Outputs + 1);

        internal static Sampled? Read(PdfStream stream, int inputs, int outputs, FunctionSource from)
        {
            PdfDictionary dictionary = stream.Dictionary;
            int bits = dictionary.GetInt32("BitsPerSample");
            if (bits is not (1 or 2 or 4 or 8 or 12 or 16 or 24 or 32) || dictionary.GetArray("Size") is not { Count: > 0 } size)
                return null;
            var sizes = new int[inputs];
            var encode = new float[inputs * 2];
            PdfArray? given = dictionary.GetArray("Encode");
            long total = (long)bits * outputs;
            for (int i = 0; i < inputs; i++)
            {
                sizes[i] = (size[i] as PdfNumber)?.ToInt32() ?? 0;
                if (sizes[i] <= 0 || (total *= sizes[i]) > uint.MaxValue)
                    return null;
                encode[i * 2] = GetNumber(given, i * 2);
                encode[(i * 2) + 1] = given is not null ? GetNumber(given, (i * 2) + 1) : Math.Max(sizes[i] - 1, 1);
            }

            ReadOnlyMemory<byte> samples = from.Decode(stream);
            if ((total + 7) / 8 > samples.Length)
                return null;
            PdfArray decode = dictionary.GetArray("Decode") ?? dictionary.GetArray("Range")!;
            return new Sampled(dictionary, outputs, samples, bits, sizes, encode, ReadNumbers(decode, outputs * 2));
        }

        // Not every corner of the cell, but the nearest and one along each axis, as in PDFium.
        private protected override bool Evaluate(ReadOnlySpan<float> inputs, Span<float> outputs)
        {
            Span<float> encoded = stackalloc float[inputs.Length];
            Span<int> index = stackalloc int[inputs.Length];
            Span<long> step = stackalloc long[inputs.Length];
            long at = 0,
                next = 1;
            for (int i = 0; i < inputs.Length; i++)
            {
                step[i] = next;
                next *= _sizes[i];
                encoded[i] = Interpolate(inputs[i], Domain[i * 2], Domain[(i * 2) + 1], _encode[i * 2], _encode[(i * 2) + 1]);
                index[i] = (int)Math.Clamp((long)encoded[i], 0, _sizes[i] - 1);
                at += index[i] * step[i];
            }

            float highest = uint.MaxValue >> (32 - _bits);
            for (int j = 0; j < Outputs; j++)
            {
                float sample = GetSample((at * Outputs) + j),
                    value = sample;
                for (int i = 0; i < inputs.Length; i++)
                {
                    if (index[i] == _sizes[i] - 1)
                    {
                        if (index[i] == 0)
                            value = encoded[i] * sample;
                    }
                    else
                    {
                        value += (encoded[i] - index[i]) * (GetSample(((at + step[i]) * Outputs) + j) - sample);
                    }
                }

                outputs[j] = Interpolate(value, 0, highest, _decode[j * 2], _decode[(j * 2) + 1]);
            }

            return true;
        }

        private float GetSample(long number)
        {
            ReadOnlySpan<byte> bytes = _samples.Span;
            long bit = number * _bits;
            int at = (int)(bit / 8);
            if (_bits < 8)
                return (bytes[at] >> (8 - _bits - (int)(bit % 8))) & ((1 << _bits) - 1);
            if (_bits == 12)
            {
                return bit % 8 == 0 ? (bytes[at] << 4) | (bytes[at + 1] >> 4) : ((bytes[at] & 15) << 8) | bytes[at + 1];
            }

            uint value = 0;
            for (int i = 0; i < _bits / 8; i++)
                value = (value << 8) | bytes[at + i];
            return value;
        }
    }

    /// <summary>A power of the input, between two numbers for each output.</summary>
    private sealed class Exponential : PdfFunction
    {
        private readonly float[] _first;
        private readonly float[] _last;
        private readonly float _exponent;

        private Exponential(PdfDictionary dictionary, float[] first, float[] last, float exponent, int inputs)
            : base(dictionary, first.Length * inputs)
        {
            _first = first;
            _last = last;
            _exponent = exponent;
        }

        internal override long Cost => 4L * Outputs;

        internal static Exponential? Read(PdfDictionary dictionary, int inputs, int outputs)
        {
            if (dictionary["N"] is not PdfNumber exponent)
                return null;
            PdfArray? first = dictionary.GetArray("C0"),
                last = dictionary.GetArray("C1");
            if (outputs == 0)
                outputs = Math.Max(first?.Count ?? 1, 1);
            if ((long)outputs * inputs > MaxValues)
                return null;
            float[] from = first is not null ? ReadNumbers(first, outputs) : new float[outputs];
            float[] to = last is not null ? ReadNumbers(last, outputs) : [.. Enumerable.Repeat(1f, outputs)];
            return new Exponential(dictionary, from, to, (float)exponent.Value, inputs);
        }

        private protected override bool Evaluate(ReadOnlySpan<float> inputs, Span<float> outputs)
        {
            for (int i = 0; i < inputs.Length; i++)
            {
                float power = MathF.Pow(inputs[i], _exponent);
                for (int j = 0; j < _first.Length; j++)
                    outputs[(i * _first.Length) + j] = _first[j] + (power * (_last[j] - _first[j]));
            }

            return true;
        }
    }

    /// <summary>Functions one after another along the input.</summary>
    private sealed class Stitched : PdfFunction
    {
        private readonly PdfFunction[] _parts;
        private readonly float[] _bounds;
        private readonly float[] _encode;

        private Stitched(PdfDictionary dictionary, PdfFunction[] parts, float[] bounds, float[] encode)
            : base(dictionary, parts[0].Outputs)
        {
            _parts = parts;
            _bounds = [Domain[0], .. bounds, Domain[1]];
            _encode = encode;
            Cost = parts.Max(part => part.Cost) + parts.Length;
        }

        internal override long Cost { get; }

        internal static Stitched? Read(PdfDictionary dictionary, FunctionSource from, int depth)
        {
            if (
                dictionary.GetArray("Functions") is not { Count: > 0 } functions
                || dictionary.GetArray("Bounds") is not { } bounds
                || dictionary.GetArray("Encode") is not { } encode
                || bounds.Count < functions.Count - 1
                || encode.Count / 2 < functions.Count
            )
            {
                return null;
            }

            var parts = new PdfFunction[functions.Count];
            for (int i = 0; i < parts.Length; i++)
            {
                if (
                    PdfFunction.Read(functions[i], from, depth + 1) is not { Inputs: 1 } part
                    || part.Outputs != (parts[0] ?? part).Outputs
                )
                    return null;
                parts[i] = part;
            }

            return new Stitched(dictionary, parts, ReadNumbers(bounds, parts.Length - 1), ReadNumbers(encode, parts.Length * 2));
        }

        private protected override bool Evaluate(ReadOnlySpan<float> inputs, Span<float> outputs)
        {
            float input = inputs[0];
            int part = 0;
            while (part + 1 < _parts.Length && !(input < _bounds[part + 1]))
                part++;
            float encoded = Interpolate(input, _bounds[part], _bounds[part + 1], _encode[part * 2], _encode[(part * 2) + 1]);
            return _parts[part].Call([encoded], outputs);
        }
    }

    /// <summary>A program in a small part of PostScript.</summary>
    private sealed class Calculator : PdfFunction
    {
        private readonly PostScriptProgram _program;

        private Calculator(PdfDictionary dictionary, int outputs, PostScriptProgram program)
            : base(dictionary, outputs) => _program = program;

        internal override long Cost => _program.Length;

        internal static Calculator? Read(PdfStream stream, int outputs, FunctionSource from) =>
            PostScriptProgram.Read(from.Decode(stream).Span, from.Work) is { } program
                ? new Calculator(stream.Dictionary, outputs, program)
                : null;

        private protected override bool Evaluate(ReadOnlySpan<float> inputs, Span<float> outputs) =>
            _program.Run(inputs, outputs[..Outputs]);
    }
}
