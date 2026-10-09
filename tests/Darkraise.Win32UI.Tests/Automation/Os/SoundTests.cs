using System.Runtime.Versioning;
using Darkraise.Win32UI.Automation.Os;

namespace Darkraise.Win32UI.Tests.Automation.Os;

[SupportedOSPlatform("windows")]
public class SoundTests
{
    /// <summary>
    /// Checks whether an audio endpoint is available. The COM-based volume
    /// APIs return 0 / false when there is no audio device, so tests that
    /// set volume or mute state should skip in that case.
    /// </summary>
    static bool HasAudioEndpoint()
    {
        // If GetVolume returns 0 AND IsMuted is false, there's likely no device.
        // We do a quick set/get round-trip to confirm.
        try
        {
            var v = Sound.GetVolume();
            Sound.SetVolume(v); // no-op if no device
            // Re-read — if the value we wrote back differs, the device exists.
            // Since a device at volume 0 is valid, we try a non-zero write:
            if (v == 0f)
            {
                Sound.SetVolume(0.5f);
                var readBack = Sound.GetVolume();
                Sound.SetVolume(v); // restore
                return readBack > 0f;
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    [Fact]
    public void SystemSoundType_HasExpectedValues()
    {
        Assert.Equal(0, (int)SystemSoundType.Asterisk);
        Assert.Equal(1, (int)SystemSoundType.Beep);
        Assert.Equal(2, (int)SystemSoundType.Exclamation);
        Assert.Equal(3, (int)SystemSoundType.Hand);
        Assert.Equal(4, (int)SystemSoundType.Question);
    }

    [Fact]
    public void SystemSoundType_AllValuesDefined()
    {
        var values = Enum.GetValues<SystemSoundType>();
        Assert.Equal(5, values.Length);
    }

    [Fact]
    public void GetVolume_ReturnsValueInRange()
    {
        var volume = Sound.GetVolume();
        Assert.InRange(volume, 0f, 1f);
    }

    [Fact]
    public void SetVolume_ClampsToValidRange()
    {
        if (!HasAudioEndpoint())
            return;

        var original = Sound.GetVolume();
        try
        {
            Sound.SetVolume(-0.5f);
            Assert.InRange(Sound.GetVolume(), 0f, 1f);

            Sound.SetVolume(1.5f);
            Assert.InRange(Sound.GetVolume(), 0f, 1f);
        }
        finally
        {
            Sound.SetVolume(original);
        }
    }

    [Fact]
    public void SetVolume_RoundTrip()
    {
        if (!HasAudioEndpoint())
            return;

        var original = Sound.GetVolume();
        try
        {
            Sound.SetVolume(0.5f);
            var result = Sound.GetVolume();
            Assert.InRange(result, 0.45f, 0.55f);
        }
        finally
        {
            Sound.SetVolume(original);
        }
    }

    [Fact]
    public void IsMuted_GetDoesNotThrow()
    {
        _ = Sound.IsMuted;
    }

    [Fact]
    public void IsMuted_SetAndRestore()
    {
        if (!HasAudioEndpoint())
            return;

        var originalMuted = Sound.IsMuted;
        try
        {
            Sound.IsMuted = !originalMuted;
            Assert.Equal(!originalMuted, Sound.IsMuted);
        }
        finally
        {
            Sound.IsMuted = originalMuted;
        }
    }

    [Fact]
    public void Stop_DoesNotThrow()
    {
        Sound.Stop();
    }
}
