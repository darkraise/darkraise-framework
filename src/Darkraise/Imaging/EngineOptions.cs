namespace Darkraise.Imaging;

public enum GpuMode
{
    Auto,
    ForceOn,
    Off,
}

public sealed record EngineOptions
{
    public string? ApplicationName { get; init; } // null: ImagingProcess.ApplicationName (D-ED10)
    public long? MemoryBudgetBytes { get; init; } // default: 70% of physical RAM (FR-ENG-06)
    public int? UndoSteps { get; init; } // null: each document's history keeps its default capacity
    public long? ScratchLimitBytes { get; init; } // null: no limit; a spill that would pass it is refused
    public string? ScratchDirectory { get; init; } // user-selectable drive (FR-ENG-06)
    public int? WorkerThreads { get; init; } // default: physical cores
    public GpuMode Gpu { get; init; } = GpuMode.Auto;
    public Func<Darkraise.Imaging.Gpu.ITileAccelerator>? AcceleratorFactory { get; init; }
    public RecoveryOptions Recovery { get; init; } = new();
    public Formats.Raw.IRawDecoder? RawDecoder { get; init; } // null: the engine's own, Formats.Raw.RawDecoder
    public Darkraise.Imaging.Codecs.CodecRegistry? Codecs { get; init; } // null: CodecRegistry.CreateDefault()
    public Text.ITextBackend? Text { get; init; } // null: text layers draw nothing and cannot be edited; UsePortableText() sets one
    public Text.IFontCatalog? Fonts { get; init; } // null: no font list to offer

    /// <summary>
    /// Whether opening a <c>.dfp</c> may look for the camera raw file it was developed from on a network path. Off by
    /// default, because whoever made the document chose the path, and Windows signs in to the server of a network path with
    /// the person's credentials: the file is then left alone, the warning is
    /// <see cref="ImportWarningKind.DevelopSourceNotChecked"/>, and the document keeps its settings, the path and the hash.
    /// A UNC path, a <c>file:</c> address and a device path of anything but a drive letter are network paths, on every system;
    /// a mapped drive letter is a local path. Files that the application opens by itself are not affected.
    /// </summary>
    public bool CheckNetworkDevelopSources { get; init; }

    public string? WebPUnavailableNote { get; init; } // the host's reason, shown on the unsupported WebP row
}
