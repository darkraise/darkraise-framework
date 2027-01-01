using Darkraise.Imaging;

namespace Darkraise.Inference.Running;

/// <summary>
/// A model that is loaded again after its device was lost. What ran at that moment fails, and the next use loads. A second loss
/// within a minute, which a failed loading is too, makes the model fail for good. A use that finds too little memory loses nothing.
/// One thread uses it.
/// </summary>
/// <param name="model">The model, which is disposed with this object or when its device is lost.</param>
/// <param name="load">Loads it again. Files that are gone, damaged or not those of before by then are a loss too.</param>
/// <param name="clock">Tells the time between two losses.</param>
internal sealed class ReloadingModel<TModel>(TModel model, Func<CancellationToken, TModel> load, TimeProvider clock) : IDisposable
    where TModel : class, IDisposable
{
    private static readonly TimeSpan LeastBetweenLosses = TimeSpan.FromMinutes(1);

    private TModel? _model = model;
    private long? _lastLoss;
    private string? _whyGone;

    /// <summary>Works with the model, after loading it if it is not there.</summary>
    /// <exception cref="ComputeDeviceException">
    /// The device was lost now or has too little memory, or the model is gone for good.
    /// </exception>
    internal void Use(Action<TModel> use, CancellationToken cancellationToken)
    {
        if (_whyGone is not null)
            throw new ComputeDeviceException(_whyGone);
        try
        {
            _model ??= Load(cancellationToken);
            use(_model);
        }
        catch (ComputeDeviceException e) when (_model is null || !e.IsOutOfMemory)
        {
            long now = clock.GetTimestamp();
            if (_lastLoss is { } last && clock.GetElapsedTime(last, now) < LeastBetweenLosses)
                _whyGone = $"{e.Message} It was the second failure within a minute, so the model is not loaded again.";
            _lastLoss = now;
            Dispose();
            if (_whyGone is not null)
                throw new ComputeDeviceException(_whyGone, e);
            throw;
        }
    }

    public void Dispose()
    {
        _model?.Dispose();
        _model = null;
    }

    private TModel Load(CancellationToken cancellationToken)
    {
        try
        {
            return load(cancellationToken);
        }
        // The options were right for the files of before.
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FileFormatException or ArgumentException)
        {
            throw new ComputeDeviceException($"The model could not be loaded again: {e.Message}", e);
        }
    }
}
