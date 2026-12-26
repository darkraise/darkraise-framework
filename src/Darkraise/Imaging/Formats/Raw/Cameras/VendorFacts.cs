namespace Darkraise.Imaging.Formats.Raw.Cameras;

/// <summary>What a maker's file, or the decoder of its samples, says about the levels.</summary>
internal sealed record FileLevels
{
    /// <summary>The bits of a stored sample after <see cref="Table"/>, 8-16.</summary>
    public required int Bits { get; init; }

    /// <summary>The channels of the frame: 1 or 3.</summary>
    public int Channels { get; init; } = 1;

    /// <summary>
    /// The black of each place of a pattern that starts at the active area's corner: its rows, then its columns, then the
    /// channels. Empty, or all 0, when the file states none.
    /// </summary>
    public int[] Black { get; init; } = [];

    /// <summary>
    /// The pattern's width: 2 for a mosaic, 6 for the X-Trans files that state it so, 4 for a SuperCCD whose columns are the
    /// staggered ones, 1 for three channels.
    /// </summary>
    public int BlackColumns { get; init; } = 2;

    /// <summary>The pattern's height, likewise.</summary>
    public int BlackRows { get; init; } = 2;

    /// <summary>The white level the file states, or 0.</summary>
    public int White { get; init; }

    /// <summary>
    /// The white of samples that a decoder has scaled itself, as those of Canon's sRAW, whose camera the table lists with the
    /// levels of its sensor; 0 for samples as they were stored.
    /// </summary>
    public int DecodedWhite { get; init; }

    /// <summary>The table every stored sample goes through first; null when there is none or the decoder has applied it.</summary>
    public ushort[]? Table { get; init; }
}

/// <summary>Puts the file's facts and <see cref="CameraTable"/>'s together, in dcraw's order of precedence.</summary>
internal static class VendorFacts
{
    /// <summary>
    /// The colour facts: the table's matrix, else <paramref name="fileMatrix"/>, else none
    /// (<see cref="CameraColorBuilder.WithoutMatrix"/>).
    /// </summary>
    /// <param name="make">The maker's name as <see cref="VendorTiff.Make"/> gives it.</param>
    /// <param name="model">The model as <see cref="VendorTiff.Model"/> gives it.</param>
    /// <param name="asShotGains">
    /// The gains of red, green and blue in any scale; empty when the file states none. A gain of 0, or one beyond the range of a
    /// float, counts as none stated.
    /// </param>
    /// <param name="fileMatrix">XYZ (D65) to camera, nine numbers row by row, or empty.</param>
    /// <remarks>
    /// The matrices of some backs, in the table and in their files, count from channels that are already equal for white. They
    /// hold nothing of what the sensor answers to daylight, for which the nearest thing the file has is its as-shot balance.
    /// </remarks>
    public static RawCameraColor Color(
        string make,
        string model,
        ReadOnlySpan<double> asShotGains,
        ReadOnlySpan<double> fileMatrix = default
    )
    {
        ReadOnlySpan<double> gains = AreGains(asShotGains) ? asShotGains[..3] : [];
        ReadOnlySpan<double> matrix =
            CameraTable.TryFind(make, model, out CameraEntry camera) && camera.HasMatrix ? camera.Matrix : fileMatrix;
        if (matrix.IsEmpty)
            return CameraColorBuilder.WithoutMatrix(gains, make, model);
        if (gains.IsEmpty || !IsBalanced(matrix))
            return CameraColorBuilder.Create(matrix, gains, make, model);

        double[] unbalanced = matrix.ToArray();
        for (int i = 0; i < unbalanced.Length; i++)
            unbalanced[i] *= gains[1] / gains[i / 3];
        return CameraColorBuilder.Create(unbalanced, gains, make, model);
    }

    /// <summary>
    /// The levels. White: <see cref="FileLevels.DecodedWhite"/>, else the table's, else <see cref="FileLevels.White"/>, else the
    /// most <see cref="FileLevels.Bits"/> bits hold. Black: the table's unless it is only a fallback, else
    /// <see cref="FileLevels.Black"/>, else the fallback, else 0; with a <see cref="FileLevels.DecodedWhite"/> the table's black
    /// does not count.
    /// </summary>
    /// <param name="make">As in <see cref="Color"/>.</param>
    /// <param name="model">As in <see cref="Color"/>.</param>
    /// <param name="file">What the file and its decoder say.</param>
    /// <exception cref="MalformedFileException">The white level is not above the black one.</exception>
    public static RawLevels Levels(string make, string model, FileLevels file)
    {
        int places = file.BlackRows * file.BlackColumns * file.Channels;
        if (file.Black.Length != 0 && file.Black.Length != places)
            throw new ArgumentException($"{file.Black.Length} black levels for {places} places.", nameof(file));

        CameraTable.TryFind(make, model, out CameraEntry camera);
        bool isDecoded = file.DecodedWhite != 0;
        int white =
            isDecoded ? file.DecodedWhite
            : camera.White != 0 ? camera.White
            : file.White != 0 ? file.White
            : (1 << file.Bits) - 1;
        int tableBlack = isDecoded ? 0 : camera.Black;
        bool isPattern = file.Black.AsSpan().ContainsAnyExcept(0) && (tableBlack == 0 || camera.BlackIsFallback);
        double[] black = isPattern
            ? Array.ConvertAll(file.Black, level => (double)level)
            : [.. Enumerable.Repeat((double)tableBlack, file.Channels)];
        if (!(black.Max() < white))
            throw new MalformedFileException(
                $"The raw file's white level of {white} is not above its black level of {black.Max()}."
            );

        return new RawLevels
        {
            Table = file.Table,
            BlackColumns = isPattern ? file.BlackColumns : 1,
            BlackRows = isPattern ? file.BlackRows : 1,
            Black = black,
            White = [.. Enumerable.Repeat((double)white, file.Channels)],
        };
    }

    // No sensor's own channels answer alike to white; those of the cameras known differ by a twelfth and more.
    private static bool IsBalanced(ReadOnlySpan<double> xyzToCamera)
    {
        const double Most = 1.02;
        ReadOnlySpan<double> white = [0.95047, 1, 1.08883];
        double least = double.MaxValue;
        double largest = double.MinValue;
        for (int row = 0; row < xyzToCamera.Length; row += 3)
        {
            double answer = xyzToCamera[row] * white[0] + xyzToCamera[row + 1] * white[1] + xyzToCamera[row + 2] * white[2];
            least = Math.Min(least, answer);
            largest = Math.Max(largest, answer);
        }

        return least > 0 && largest <= least * Most;
    }

    // As the floats that keep them: 1e300 is none.
    private static bool AreGains(ReadOnlySpan<double> gains)
    {
        if (gains.Length < 3)
            return false;
        foreach (double gain in gains[..3])
        {
            if (!(gain > 0) || !float.IsNormal((float)gain))
                return false;
        }

        return true;
    }
}
