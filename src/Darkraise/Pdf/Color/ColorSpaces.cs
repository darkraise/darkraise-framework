// Origin: https://pdfium.googlesource.com/pdfium/ (core/fpdfapi/page/cpdf_colorspace.cpp, cpdf_docpagedata.cpp, cpdf_indexedcs.cpp, cpdf_patterncs.cpp)
// Version: PDFium 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Collections.Concurrent;
using System.Numerics;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Color;

/// <summary>The colour spaces of a file, which are kept until they take too much memory.</summary>
internal sealed class ColorSpaces(PdfFile file)
{
    private const long MaxBytes = 64L << 20;
    private const int MaxDepth = 16;
    private const int BytesPerSpace = 512;
    private const int BytesPerProfile = 1 << 20;

    private readonly ConcurrentDictionary<PdfArray, PdfColorSpace?> _spaces = new();
    private long _bytes;

    /// <summary>Finds a colour space.</summary>
    /// <param name="source">A name or an array.</param>
    /// <param name="resources">Where names are looked up; null when they are not.</param>
    /// <param name="work">What reading it counts for.</param>
    /// <param name="cancellationToken">Stops the reading.</param>
    /// <returns>The space; null when it is none, or damaged.</returns>
    internal PdfColorSpace? Find(PdfObject source, PdfDictionary? resources, PdfWork work, CancellationToken cancellationToken) =>
        Find(source, resources, new Request(work, cancellationToken), 0);

    private PdfColorSpace? Find(PdfObject source, PdfDictionary? resources, in Request request, int depth)
    {
        if (depth > MaxDepth)
            return null;
        if (source is PdfName name)
            return FindNamed(name.Value, resources?.GetDictionary("ColorSpace"), request, depth);
        if (source is not PdfArray { Count: > 0 } array)
            return null;
        if (array.Count == 1)
            return Find(array[0], resources, request, depth + 1);
        if (_spaces.TryGetValue(array, out PdfColorSpace? known))
            return known;
        long before = request.Work.Done;
        request.CancellationToken.ThrowIfCancellationRequested();
        request.Work.Charge(BytesPerSpace);
        PdfColorSpace? space = Read(array, request, depth);
        if (Interlocked.Add(ref _bytes, request.Work.Done - before) > MaxBytes)
        {
            Interlocked.Exchange(ref _bytes, 0);
            _spaces.Clear();
        }

        // What is too deep here may not be elsewhere.
        if (depth == 0 || space is not null)
            _spaces[array] = space;
        return space;
    }

    // A page may say what the colours of a device are.
    private PdfColorSpace? FindNamed(string name, PdfDictionary? spaces, in Request request, int depth)
    {
        PdfColorSpace? space = name == "Pattern" ? PatternColorSpace.Default : DeviceColorSpace.Find(name);
        if (spaces is null)
            return space;
        PdfObject own = spaces[
            space?.Family switch
            {
                null => name,
                PdfColorFamily.DeviceGray => "DefaultGray",
                PdfColorFamily.DeviceRgb => "DefaultRGB",
                PdfColorFamily.DeviceCmyk => "DefaultCMYK",
                _ => "",
            }
        ];
        return space is not null && own is PdfNull ? space : Find(own, null, request, depth + 1);
    }

    private PdfColorSpace? Read(PdfArray array, in Request request, int depth)
    {
        string family = (array[0] as PdfName)?.Value ?? "";
        PdfDictionary? properties = array.GetDictionary(1);
        // PDFium looks at the first four letters.
        switch (family.Length > 4 ? family[..4] : family)
        {
            case "CalG":
                return ReadWhite(properties) is null ? null : new CalGrayColorSpace();
            case "CalR":
                return ReadCalRgb(properties);
            case "Lab":
                return ReadLab(properties);
            case "ICCB":
                return ReadProfile(array[1] as PdfStream, request, depth);
            case "Inde" or "I":
                return ReadIndexed(array, request, depth);
            case "Sepa":
                return ReadSeparation(array, request, depth);
            case "Devi":
                return ReadInks(array, request, depth);
            case "Patt":
                PdfColorSpace? colors = Find(array[1], null, request, depth + 1);
                return colors is { Family: PdfColorFamily.Pattern } ? null : new PatternColorSpace(colors);
            default:
                return null;
        }
    }

    private static CalRgbColorSpace? ReadCalRgb(PdfDictionary? properties)
    {
        if (ReadWhite(properties) is not { } white)
            return null;
        Vector3? gamma = properties!.GetArray("Gamma") is { } powers ? ReadVector(powers, 0) : null;
        Matrix4x4 matrix = properties.GetArray("Matrix") is { } rows
            ? CalRgbColorSpace.Rows(ReadVector(rows, 0), ReadVector(rows, 3), ReadVector(rows, 6))
            : Matrix4x4.Identity;
        return new CalRgbColorSpace(white, gamma, matrix);
    }

    private static LabColorSpace? ReadLab(PdfDictionary? properties)
    {
        if (ReadWhite(properties) is null)
            return null;
        return new LabColorSpace(
            properties!.GetArray("Range") is { } range
                ? new Vector4(GetNumber(range, 0), GetNumber(range, 1), GetNumber(range, 2), GetNumber(range, 3))
                : new Vector4(-100, 100, -100, 100)
        );
    }

    private static Vector3? ReadWhite(PdfDictionary? properties) =>
        properties?.GetArray("WhitePoint") is { Count: 3 } point && ReadVector(point, 0) is { X: > 0, Y: 1, Z: > 0 } white
            ? white
            : null;

    private IccColorSpace? ReadProfile(PdfStream? profile, Request request, int depth)
    {
        int components = profile?.Dictionary.GetInt32("N") ?? 0;
        if (components is not (1 or 3 or 4))
            return null;
        request.Work.Charge(BytesPerProfile);
        ReadOnlyMemory<byte> bytes = profile!.DecodeKnown(request.Work, file.Limits.MaxStreamBytes, request.CancellationToken);
        return IccColorSpace.Read(bytes, components, FindAlternate, request.CancellationToken);

        PdfColorSpace FindAlternate() =>
            Find(profile.Dictionary["Alternate"], null, request, depth + 1) is { Family: not PdfColorFamily.Pattern } space
            && space.Components == components
                ? space
                : DeviceColorSpace.OfComponents(components);
    }

    private IndexedColorSpace? ReadIndexed(PdfArray array, in Request request, int depth)
    {
        if (
            array.Count < 4
            || Find(array[1], null, request, depth + 1) is not { } colors
            || colors.Family is PdfColorFamily.Indexed or PdfColorFamily.Pattern
        )
        {
            return null;
        }

        int last = Math.Clamp((array[2] as PdfNumber)?.ToInt32() ?? 0, 0, 255);
        ReadOnlyMemory<byte> table = array[3] switch
        {
            PdfString text => text.Bytes.ToArray(),
            PdfStream stream => stream.DecodeKnown(request.Work, file.Limits.MaxStreamBytes, request.CancellationToken),
            _ => default,
        };
        request.Work.Charge(table.Length);
        return new IndexedColorSpace(colors, last, table);
    }

    private InkColorSpace? ReadSeparation(PdfArray array, in Request request, int depth)
    {
        if (array[1] is PdfName { Value: "None" })
            return new InkColorSpace(PdfColorFamily.Separation, 1, null, null);
        if (Find(array[2], null, request, depth + 1) is not { IsSpecial: false } alternate)
            return null;
        PdfFunction? function = ReadFunction(array[3], request);
        return new InkColorSpace(
            PdfColorFamily.Separation,
            1,
            alternate,
            function?.Outputs >= alternate.Components ? function : null
        );
    }

    private InkColorSpace? ReadInks(PdfArray array, in Request request, int depth) =>
        array[1] is PdfArray { Count: > 0 and <= PdfColorSpace.MaxComponents } inks
        && Find(array[2], null, request, depth + 1) is { IsSpecial: false } alternate
        && ReadFunction(array[3], request) is { } function
        && function.Outputs >= alternate.Components
            ? new InkColorSpace(PdfColorFamily.DeviceN, inks.Count, alternate, function)
            : null;

    private PdfFunction? ReadFunction(PdfObject source, in Request request) =>
        PdfFunction.Read(source, request.Work, file.Limits.MaxStreamBytes, request.CancellationToken);

    private static Vector3 ReadVector(PdfArray array, int index) =>
        new(GetNumber(array, index), GetNumber(array, index + 1), GetNumber(array, index + 2));

    private static float GetNumber(PdfArray array, int index) => (float)((array[index] as PdfNumber)?.Value ?? 0);

    private readonly record struct Request(PdfWork Work, CancellationToken CancellationToken);
}
