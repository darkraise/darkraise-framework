using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Formats.Dcp;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Editor.Tests.Panels;

/// <summary>
/// Records every posted value in order, and deliberately updates <see cref="Current"/> only when told
/// to, so a test can reproduce the real adapter's lag (EngineAdapters.cs:322-324).
///
/// <para>One fake for the whole Develop panel family, shared rather than copied: two divergent fakes of
/// one port is how a suite starts disagreeing with itself about what the port does.</para>
/// </summary>
internal sealed class RecordingDevelopPort : IDocumentDevelopPort
{
    public List<DevelopParameters> Posts { get; } = [];
    public DevelopParameters Current { get; set; } = DevelopParameters.Defaults;
    public bool TrackCurrent { get; set; } = true;
    public DevelopCameraReading? CameraReading => null;
    public IReadOnlyList<CameraProfileInfo> CameraProfiles { get; set; } = [];
    public bool IsFirstDevelopEntry => false;
    public DevelopCrop Crop => new(0, new RectD(64, 128, 512, 384));
    public bool CropMode => false;
    public SizeI OrientedSize => new(512, 384);
    public bool Recaptured => false;
    public DevelopCompareMode CompareMode => DevelopCompareMode.Off;

    public Task SetCompareAsync(DevelopCompareMode mode) => Task.CompletedTask;

    public Task UpdateAsync(DevelopParameters parameters)
    {
        Posts.Add(parameters);
        if (TrackCurrent)
            Current = parameters;
        return Task.CompletedTask;
    }

    public Task UpdateCropAsync(DevelopCrop crop, bool cropMode) => Task.CompletedTask;

    /// <summary>Every mode <see cref="SetPreviewAsync"/> was given, in order.</summary>
    public List<SharpeningPreview> Previews { get; } = [];

    public Task SetPreviewAsync(SharpeningPreview mode)
    {
        Previews.Add(mode);
        return Task.CompletedTask;
    }

    public Task<DevelopCommitOutcome> CommitAsync(IProgress<double>? p, CancellationToken ct) =>
        Task.FromResult(new DevelopCommitOutcome(true, false, false));

    public Task CancelAsync() => Task.CompletedTask;

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
