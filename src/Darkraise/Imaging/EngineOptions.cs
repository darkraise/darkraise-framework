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
    public Formats.Raw.IRawDecoder? RawDecoder { get; init; }
    public Darkraise.Imaging.Codecs.CodecRegistry? Codecs { get; init; } // null: CodecRegistry.CreateDefault()
    public Formats.IImageCodecBackend? SystemCodecs { get; init; } // JPEG/TIFF/GIF; null: those formats are unavailable
    public Text.ITextBackend? Text { get; init; } // null: text layers draw nothing and cannot be edited
    public Text.IFontCatalog? Fonts { get; init; } // null: no font list to offer
    public Formats.WebP.IWebPEncoder? WebPEncoder { get; init; } // null: WebP cannot be encoded
    public string? WebPUnavailableNote { get; init; } // the host's reason, shown on the unsupported WebP row
}
