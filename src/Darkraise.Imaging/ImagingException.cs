namespace Darkraise.Imaging;

public class ImagingException : Exception
{
    public ImagingException(string message)
        : base(message) { }

    public ImagingException(string message, Exception? inner)
        : base(message, inner) { }
}

public sealed class ScratchStorageException : ImagingException
{
    public ScratchStorageException(string message, Exception? inner = null)
        : base(message, inner) { }
}

public sealed class GpuUnavailableException : ImagingException
{
    public GpuUnavailableException(string message, Exception? inner = null)
        : base(message, inner) { }
}

/// <summary>
/// Colour-management failures (doc 03 §Errors): a profile whose class is wrong for the attempted use —
/// assigning CMYK, device-link or named-colour to a document.
/// </summary>
public sealed class ColorManagementException : ImagingException
{
    public ColorManagementException(string message, Exception? inner = null)
        : base(message, inner) { }
}
