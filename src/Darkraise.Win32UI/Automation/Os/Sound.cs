using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Darkraise.Win32UI.Automation.Os;

/// <summary>
/// Sound playback utilities using Win32 APIs and SAPI COM (zero external dependencies).
/// </summary>
[SupportedOSPlatform("windows")]
public static class Sound
{
    // SND_* flag constants used with PlaySoundW.
    const uint SND_ASYNC = 0x00000001;
    const uint SND_ALIAS = 0x00010000;
    const uint SND_FILENAME = 0x00020000;

    const string ComTrimMessage =
        "Speech synthesis and volume control resolve SAPI/Core Audio COM objects and invoke them via late-bound reflection, which is not compatible with trimming.";
    const string ComAotMessage =
        "Speech synthesis and volume control activate and late-bind COM objects, which is not supported with full ahead-of-time compilation.";

    /// <summary>
    /// Plays a WAV file.
    /// </summary>
    /// <param name="wavFilePath">Full path to the .wav file.</param>
    /// <param name="async">When <see langword="true"/>, returns immediately without waiting for playback to finish.</param>
    public static void Play(string wavFilePath, bool async = true)
    {
        uint flags = SND_FILENAME;
        if (async)
            flags |= SND_ASYNC;
        PlaySoundW(wavFilePath, 0, flags);
    }

    /// <summary>Stops any currently playing sound started by <see cref="Play"/>.</summary>
    public static void Stop() => PlaySoundW(null, 0, 0);

    /// <summary>
    /// Emits a synchronous console beep at the specified frequency and duration.
    /// </summary>
    /// <param name="frequency">Frequency of the beep in hertz (37–32767 Hz).</param>
    /// <param name="durationMs">Duration of the beep in milliseconds.</param>
    public static void Beep(int frequency = 800, int durationMs = 200) => Console.Beep(frequency, durationMs);

    /// <summary>Plays a named Windows system sound alias asynchronously.</summary>
    /// <param name="type">The system sound to play.</param>
    public static void PlaySystemSound(SystemSoundType type)
    {
        var alias = type switch
        {
            SystemSoundType.Asterisk => "SystemAsterisk",
            SystemSoundType.Beep => "SystemDefault",
            SystemSoundType.Exclamation => "SystemExclamation",
            SystemSoundType.Hand => "SystemHand",
            SystemSoundType.Question => "SystemQuestion",
            _ => "SystemDefault",
        };

        PlaySoundW(alias, 0, SND_ALIAS | SND_ASYNC);
    }

    /// <summary>
    /// Synthesizes speech from <paramref name="text"/> using the Windows SAPI SpVoice COM object.
    /// Has no effect if SAPI is not available on the current machine.
    /// </summary>
    /// <param name="text">The text to speak.</param>
    /// <param name="async">
    /// When <see langword="true"/>, the call returns immediately and speech continues in the background.
    /// When <see langword="false"/>, the call blocks until speech is complete (up to 10 seconds).
    /// </param>
    [RequiresUnreferencedCode(ComTrimMessage)]
    [RequiresDynamicCode(ComAotMessage)]
    public static void Speak(string text, bool async = false)
    {
        var voiceType = Type.GetTypeFromProgID("SAPI.SpVoice");
        if (voiceType is null)
            return;

        var voice = Activator.CreateInstance(voiceType);
        if (voice is null)
            return;

        try
        {
            // SVSFlagsAsync = 1; synchronous = 0
            uint flags = async ? 1u : 0u;
            voiceType.InvokeMember(
                "Speak",
                BindingFlags.InvokeMethod,
                binder: null,
                target: voice,
                args: [text, flags],
                culture: CultureInfo.InvariantCulture
            );

            if (!async)
            {
                voiceType.InvokeMember(
                    "WaitUntilDone",
                    BindingFlags.InvokeMethod,
                    binder: null,
                    target: voice,
                    args: [10_000],
                    culture: CultureInfo.InvariantCulture
                ); // 10-second maximum wait
            }
        }
        finally
        {
            Marshal.ReleaseComObject(voice);
        }
    }

    // -------------------------------------------------------------------------
    // Volume control via Windows Core Audio COM API
    // -------------------------------------------------------------------------

    /// <summary>Gets the system master volume as a value between 0.0 and 1.0.</summary>
    [RequiresUnreferencedCode(ComTrimMessage)]
    [RequiresDynamicCode(ComAotMessage)]
    public static float GetVolume()
    {
        var (endpoint, volume) = GetAudioEndpoint();
        if (endpoint is null || volume is null)
            return 0f;

        try
        {
            var result = (float)
                volume
                    .GetType()
                    .InvokeMember(
                        "GetMasterVolumeLevelScalar",
                        BindingFlags.InvokeMethod,
                        null,
                        volume,
                        null,
                        CultureInfo.InvariantCulture
                    )!;
            return result;
        }
        finally
        {
            ReleaseAudioEndpoint(endpoint, volume);
        }
    }

    /// <summary>Sets the system master volume (0.0 to 1.0).</summary>
    [RequiresUnreferencedCode(ComTrimMessage)]
    [RequiresDynamicCode(ComAotMessage)]
    public static void SetVolume(float level)
    {
        level = Math.Clamp(level, 0f, 1f);
        var (endpoint, volume) = GetAudioEndpoint();
        if (endpoint is null || volume is null)
            return;

        try
        {
            volume
                .GetType()
                .InvokeMember(
                    "SetMasterVolumeLevelScalar",
                    BindingFlags.InvokeMethod,
                    null,
                    volume,
                    [level, Guid.Empty],
                    CultureInfo.InvariantCulture
                );
        }
        finally
        {
            ReleaseAudioEndpoint(endpoint, volume);
        }
    }

    /// <summary>Gets or sets whether the system audio is muted.</summary>
    public static bool IsMuted
    {
        [RequiresUnreferencedCode(ComTrimMessage)]
        [RequiresDynamicCode(ComAotMessage)]
        get
        {
            var (endpoint, volume) = GetAudioEndpoint();
            if (endpoint is null || volume is null)
                return false;

            try
            {
                var result = (bool)
                    volume
                        .GetType()
                        .InvokeMember("GetMute", BindingFlags.InvokeMethod, null, volume, null, CultureInfo.InvariantCulture)!;
                return result;
            }
            finally
            {
                ReleaseAudioEndpoint(endpoint, volume);
            }
        }
        [RequiresUnreferencedCode(ComTrimMessage)]
        [RequiresDynamicCode(ComAotMessage)]
        set
        {
            var (endpoint, volume) = GetAudioEndpoint();
            if (endpoint is null || volume is null)
                return;

            try
            {
                volume
                    .GetType()
                    .InvokeMember(
                        "SetMute",
                        BindingFlags.InvokeMethod,
                        null,
                        volume,
                        [value, Guid.Empty],
                        CultureInfo.InvariantCulture
                    );
            }
            finally
            {
                ReleaseAudioEndpoint(endpoint, volume);
            }
        }
    }

    [RequiresUnreferencedCode(ComTrimMessage)]
    [RequiresDynamicCode(ComAotMessage)]
    static (object? endpoint, object? volume) GetAudioEndpoint()
    {
        try
        {
            // Create MMDeviceEnumerator COM object
            var enumeratorType = Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"));
            if (enumeratorType is null)
                return (null, null);

            var enumerator = Activator.CreateInstance(enumeratorType);
            if (enumerator is null)
                return (null, null);

            // Get default audio endpoint (eRender=0, eConsole=0)
            var device = enumeratorType.InvokeMember(
                "QueryInterface",
                BindingFlags.InvokeMethod,
                null,
                enumerator,
                null,
                CultureInfo.InvariantCulture
            );

            // Use the IMMDeviceEnumerator::GetDefaultAudioEndpoint method
            // eRender = 0, eConsole = 0
            var endpoint = enumeratorType.InvokeMember(
                "GetDefaultAudioEndpoint",
                BindingFlags.InvokeMethod,
                null,
                enumerator,
                [0, 0],
                CultureInfo.InvariantCulture
            );

            Marshal.ReleaseComObject(enumerator);

            if (endpoint is null)
                return (null, null);

            // Activate IAudioEndpointVolume via IMMDevice.Activate
            var iidAudioEndpointVolume = new Guid("5CDF2C82-841E-4546-9722-0CF74078229A");
            var volume = endpoint
                .GetType()
                .InvokeMember(
                    "Activate",
                    BindingFlags.InvokeMethod,
                    null,
                    endpoint,
                    [
                        iidAudioEndpointVolume,
                        0 /* CLSCTX_ALL */
                        ,
                        nint.Zero,
                    ],
                    CultureInfo.InvariantCulture
                );

            return (endpoint, volume);
        }
        catch
        {
            return (null, null);
        }
    }

    static void ReleaseAudioEndpoint(object? endpoint, object? volume)
    {
        try
        {
            if (volume is not null)
                Marshal.ReleaseComObject(volume);
            if (endpoint is not null)
                Marshal.ReleaseComObject(endpoint);
        }
        catch { }
    }

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool PlaySoundW(string? pszSound, nint hmod, uint fdwSound);
}

/// <summary>Windows system sound types played via the SND_ALIAS mechanism.</summary>
public enum SystemSoundType
{
    /// <summary>The asterisk (informational) system sound.</summary>
    Asterisk,

    /// <summary>The default system beep.</summary>
    Beep,

    /// <summary>The exclamation (warning) system sound.</summary>
    Exclamation,

    /// <summary>The critical stop (error) system sound.</summary>
    Hand,

    /// <summary>The question system sound.</summary>
    Question,
}
