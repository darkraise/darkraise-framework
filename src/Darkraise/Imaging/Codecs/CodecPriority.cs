namespace Darkraise.Imaging.Codecs;

/// <summary>Well-known priorities for <see cref="CodecRegistryBuilder.Add"/>; a higher priority is asked first.</summary>
public static class CodecPriority
{
    /// <summary>The priority of the built-in codecs.</summary>
    public const int Default = 0;

    /// <summary>The priority of an operating-system codec that should serve only formats nothing else handles.</summary>
    public const int SystemFallback = -100;
}
