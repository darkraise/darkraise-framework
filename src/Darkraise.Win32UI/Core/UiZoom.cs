namespace Darkraise.Win32UI.Core;

/// <summary>
/// App-wide UI zoom: one factor that multiplies every window's monitor DPI scale, so the whole UI renders
/// larger or smaller with text re-rasterized rather than stretched. Process-wide like
/// <see cref="Theming.MotionSettings"/>; zoom levels, steps and persistence belong to the app. UI thread only.
/// </summary>
public static class UiZoom
{
    public const float MinFactor = 0.1f;
    public const float MaxFactor = 10f;

    public static float Factor { get; private set; } = 1f;

    /// <summary>Raised after <see cref="Factor"/> changes; never for a value equal to the current one.</summary>
    public static event Action? Changed;

    internal static int ChangedSubscriberCountForTest => Changed?.GetInvocationList().Length ?? 0;

    public static void SetFactor(float factor)
    {
        if (!float.IsFinite(factor) || factor <= 0f)
            throw new ArgumentOutOfRangeException(nameof(factor), factor, "Zoom factor must be finite and positive.");
        float clamped = Math.Clamp(factor, MinFactor, MaxFactor);
        if (clamped == Factor)
            return;
        Factor = clamped;
        Changed?.Invoke();
    }
}
