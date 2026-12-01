using System.Diagnostics.CodeAnalysis;

namespace Darkraise.Data.Drivers;

/// <summary>
/// Caps on what a server may declare. A driver checks every length, count and iteration number it reads against these
/// before it allocates or does the work that number sizes, and fails with a <see cref="DatabaseProtocolException"/>
/// when one is exceeded. Each limit is at least 1: a setter given zero or less throws
/// <see cref="ArgumentOutOfRangeException"/>.
/// </summary>
[Experimental("DRDATA001")]
public sealed class DatabaseLimits
{
    /// <summary>The largest single field value, in bytes. Default 64 MiB.</summary>
    public int MaxFieldBytes
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value, nameof(MaxFieldBytes));
            field = value;
        }
    } = 64 * 1024 * 1024;

    /// <summary>The largest row, in bytes. Default 65 MiB.</summary>
    public int MaxRowBytes
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value, nameof(MaxRowBytes));
            field = value;
        }
    } = 65 * 1024 * 1024;

    /// <summary>The largest protocol message, in bytes. Default 65 MiB.</summary>
    public int MaxMessageBytes
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value, nameof(MaxMessageBytes));
            field = value;
        }
    } = 65 * 1024 * 1024;

    /// <summary>The most elements an array value may hold. Default 10,000,000.</summary>
    public int MaxArrayLength
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value, nameof(MaxArrayLength));
            field = value;
        }
    } = 10_000_000;

    /// <summary>The most bytes a connection reads and discards to return to an idle state. Default 16 MiB.</summary>
    public int MaxDrainBytes
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value, nameof(MaxDrainBytes));
            field = value;
        }
    } = 16 * 1024 * 1024;

    /// <summary>The most columns a result may declare. Default 1,664.</summary>
    public int MaxColumns
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value, nameof(MaxColumns));
            field = value;
        }
    } = 1_664;

    /// <summary>The most iterations a server may ask of a SCRAM exchange. Default 100,000.</summary>
    public int MaxScramIterations
    {
        get;
        init
        {
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(value, nameof(MaxScramIterations));
            field = value;
        }
    } = 100_000;
}
