namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Audio;
using Darkraise.Win32UI.Controls;

/// <summary>Fluent builder for <see cref="WaveformView"/>.</summary>
public class WaveformViewBuilder : ViewBuilder<WaveformView, WaveformViewBuilder>
{
    public WaveformViewBuilder()
        : base(new WaveformView()) { }

    /// <summary>Sets whether the caption is shown under the waveform.</summary>
    public WaveformViewBuilder ShowCaption(bool show = true)
    {
        Control.ShowCaption = show;
        return this;
    }

    /// <summary>Sets the player the view follows and seeks.</summary>
    public WaveformViewBuilder Player(AudioPlayer? player)
    {
        Control.Player = player;
        return this;
    }
}
