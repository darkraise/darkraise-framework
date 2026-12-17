namespace Darkraise.Win32UIDemo.Demos;

using System.Buffers.Binary;
using Darkraise.Audio;
using Darkraise.IO;
using Darkraise.Win32UI.Audio;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

internal static class WaveformViewDemos
{
    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "WaveformView",
            IconKind.AudioWaveform,
            () =>
                Page(
                    "WaveformView",
                    "Shows an audio file's waveform and plays it through an AudioPlayer. A click or a drag seeks on release; "
                        + "Space plays or pauses, Left and Right move five seconds, Home and End go to either end.",
                    new WaveformViewPage()
                )
        );
    }

    private const string PlaygroundCode = """
        AudioDecoderRegistry decoders = AudioDecoderRegistry.CreateDefault().WithWindowsAudio();
        using (AudioStream stream = decoders.OpenFile(path))
            waveform.SetAudio(stream.Info, WaveformPeaks.Compute(stream, WaveformView.PeakColumns));   // off the UI thread

        var player = new AudioPlayer(decoders.OpenFile(path)) { Volume = 0.8f };   // owns its stream
        waveform.Player = player;           // follows and seeks it
        play.Click += () => player.IsPlaying = !player.IsPlaying;
        loop.CheckedChanged += on => player.Loop = on;
        volume.ValueChanged += value => player.Volume = (float)value;
        waveform.PlaybackChanged += (_, _) => play.Text = player.IsPlaying ? "Pause" : "Play";
        """;

    private const string StatesCode = """
        View.WaveformView().Build()                                    // "No audio"
        waveform.SetReading(info);                                     // "Reading…"
        waveform.SetFailed("The file is not a WAVE file.");
        waveform.SetAudio(info, peaks);                                // silent, short, 6 channels, mono
        View.WaveformView().ShowCaption(false).Build()
        """;

    private const int SampleRate = 44100;

    /// <summary>
    /// A WAVE file of 16-bit samples: a rising chirp on the left; on the right a noise burst each second that dies away.
    /// </summary>
    private static byte[] SampleWav()
    {
        const int Seconds = 8;
        int frames = SampleRate * Seconds;
        var samples = new short[frames * 2];
        var random = new Random(7);
        double phase = 0;
        for (int f = 0; f < frames; f++)
        {
            double t = (double)f / SampleRate;
            double frequency = 200 + (1800 * t / Seconds);
            phase += 2 * Math.PI * frequency / SampleRate;
            double swell = 0.35 + (0.55 * Math.Sin(Math.PI * t / Seconds));
            double burst = Math.Exp(-(t % 1.0) * 9) * (t % 2.0 < 1.0 ? 0.9 : 0.45);
            samples[2 * f] = (short)(Math.Sin(phase) * swell * short.MaxValue);
            samples[(2 * f) + 1] = (short)(((random.NextDouble() * 2) - 1) * burst * short.MaxValue);
        }

        return Wav(2, SampleRate, samples);
    }

    private static byte[] Wav(int channels, int rate, short[] samples)
    {
        int data = samples.Length * 2;
        var file = new byte[44 + data];
        "RIFF"u8.CopyTo(file);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(4), (uint)(36 + data));
        "WAVEfmt "u8.CopyTo(file.AsSpan(8));
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(16), 16);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(20), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(22), (ushort)channels);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(24), (uint)rate);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(28), (uint)(rate * channels * 2));
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(32), (ushort)(channels * 2));
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(34), 16);
        "data"u8.CopyTo(file.AsSpan(36));
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(40), (uint)data);
        for (int i = 0; i < samples.Length; i++)
            BinaryPrimitives.WriteInt16LittleEndian(file.AsSpan(44 + (2 * i)), samples[i]);
        return file;
    }

    private static AudioStream Open(byte[] wav) => AudioDecoderRegistry.CreateDefault().Open(ByteSource.FromMemory(wav), null);

    private static WaveformView Loaded(byte[] wav, int width = 240, int height = 112)
    {
        var view = View.WaveformView().Width(width).Height(height).Build();
        using AudioStream stream = Open(wav);
        view.SetAudio(stream.Info, WaveformPeaks.Compute(stream, WaveformView.PeakColumns));
        return view;
    }

    private static short[] Tone(int frames, int channels, double frequency, int rate, double level)
    {
        var samples = new short[frames * channels];
        for (int f = 0; f < frames; f++)
        {
            for (int c = 0; c < channels; c++)
                samples[(f * channels) + c] = (short)(
                    Math.Sin(2 * Math.PI * frequency * (c + 1) * f / rate) * level * short.MaxValue
                );
        }
        return samples;
    }

    // A low tone whose level swells and fades over two minutes, so a long file still reads as a waveform.
    private static short[] Swells(int frames, int rate)
    {
        var samples = new short[frames];
        for (int f = 0; f < frames; f++)
        {
            double t = (double)f / rate;
            double level = 0.15 + (0.75 * Math.Abs(Math.Sin(Math.PI * t / 120)));
            samples[f] = (short)(Math.Sin(2 * Math.PI * 3 * t) * level * short.MaxValue);
        }
        return samples;
    }

    private static Control LabelOver(string caption, Control control)
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Xs };
        stack.Add(
            new Label
            {
                Text = caption,
                FontSizeKind = FontSize.Sm,
                TextColor = ThemeColor.Muted,
            }
        );
        stack.Add(control);
        return stack;
    }

    private static Control Wrap(params Control[] items)
    {
        int spacing = ThemeManager.Current.SpacingMd;
        var wrap = new LPC.WrapPanel { HSpacing = spacing, VSpacing = spacing };
        foreach (var item in items)
            wrap.Add(item);
        return wrap;
    }

    /// <summary>The page's playground is what <c>tools/capture.sh --state</c> drives: one capture per state of the view.</summary>
    private sealed class WaveformViewPage : LPC.StackPanel, ICaptureStates
    {
        private const int PlaygroundHeight = 200;

        private readonly byte[] _sample = SampleWav();
        private readonly WaveformView _waveform;
        private readonly AudioPlayer _player;
        private readonly Button _play;
        private readonly CheckBox _loop = new() { Text = "Loop" };
        private readonly Slider _volume;
        private readonly Control _states;

        public WaveformViewPage()
        {
            Gap = LPC.StackGap.Lg;

            _waveform = View.WaveformView().Height(PlaygroundHeight).Build();
            using (AudioStream stream = Open(_sample))
                _waveform.SetAudio(stream.Info, WaveformPeaks.Compute(stream, WaveformView.PeakColumns));
            _player = new AudioPlayer(Open(_sample)) { Volume = 0.8f };
            _waveform.Player = _player;
            _waveform.PlaybackChanged += (_, _) => ShowPlayback();

            _play = View.Button("Play")
                .Variant(ButtonVariant.Outline)
                .OnClick(() => _player.IsPlaying = !_player.IsPlaying)
                .Build();
            _play.Click += ShowPlayback;
            _loop.CheckedChanged += on => _player.Loop = on;
            _volume = new Slider
            {
                Min = 0,
                Max = 1,
                Step = 0.01,
                Value = 0.8,
                Width = ThemeManager.Current.Cell * 5,
            };
            _volume.ValueChanged += value => _player.Volume = (float)value;

            short[] silence = new short[SampleRate * 2];
            Control volume = View.HStack(new Label { Text = "Volume" }, _volume)
                .Gap(LPC.StackGap.Sm)
                .Align(Darkraise.Win32UI.Layout.StackAlign.Center)
                .Build();
            Add(
                Section(
                    "Playground",
                    PlaygroundCode,
                    View.HStack(_play, _loop, volume)
                        .Gap(LPC.StackGap.Md)
                        .Align(Darkraise.Win32UI.Layout.StackAlign.Center)
                        .Build(),
                    _waveform
                )
            );
            _states = Wrap(
                LabelOver("Empty", View.WaveformView().Width(240).Height(112).Build()),
                LabelOver("Reading", Reading()),
                LabelOver("Failed", Failed()),
                LabelOver("Silent", Loaded(Wav(1, 22050, silence))),
                LabelOver("10 ms", Loaded(Wav(1, 8000, Tone(80, 1, 440, 8000, 0.8)))),
                LabelOver("6 channels", Loaded(Wav(6, 48000, Tone(48000, 6, 220, 48000, 0.5)))),
                LabelOver("No caption", NoCaption())
            );
            Add(Section("States", StatesCode, _states));
            ShowPlayback();
        }

        public IReadOnlyList<string> States { get; } =
        ["loaded", "playing", "empty", "reading", "failed", "worst-case", "states"];

        public Task EnterAsync(string state)
        {
            _player.IsPlaying = false;
            using (AudioStream stream = Open(_sample))
                _waveform.SetAudio(stream.Info, WaveformPeaks.Compute(stream, WaveformView.PeakColumns));
            _waveform.Player = _player;
            _player.Seek(0);

            switch (state)
            {
                case "playing":
                    // The playhead part-way, as playing shows it, without sound in a capture.
                    _player.Seek((long)(SampleRate * 3.4));
                    break;
                case "empty":
                    _waveform.Player = null;
                    _waveform.Clear();
                    break;
                case "reading":
                    _waveform.Player = null;
                    _waveform.SetReading(new AudioStreamInfo("MP3", 44100, 2, null, 192_000, null));
                    break;
                case "failed":
                    _waveform.Player = null;
                    _waveform.SetFailed("The file is not a WAVE file: its RIFF header is missing.");
                    break;
                case "worst-case":
                    // Ten minutes at 8 kHz in one view: each pixel column holds about 2,400 frames.
                    _waveform.Player = null;
                    byte[] longFile = Wav(1, 8000, Swells(8000 * 600, 8000));
                    using (AudioStream stream = Open(longFile))
                        _waveform.SetAudio(stream.Info, WaveformPeaks.Compute(stream, WaveformView.PeakColumns));
                    _waveform.Position = 8000 * 599;
                    break;
            }

            ShowPlayback();
            for (Control? ancestor = Parent; ancestor is not null; ancestor = ancestor.Parent)
            {
                if (ancestor is ScrollViewer page)
                {
                    page.ScrollIntoView(state == "states" ? _states : _waveform);
                    break;
                }
            }

            return Task.CompletedTask;
        }

        protected override void OnDisposing()
        {
            _waveform.Player = null;
            _player.Dispose();
            base.OnDisposing();
        }

        private static WaveformView Reading()
        {
            var view = View.WaveformView().Width(240).Height(112).Build();
            view.SetReading(new AudioStreamInfo("Vorbis", 44100, 2, 44100 * 75, 128_000, null));
            return view;
        }

        private static WaveformView Failed()
        {
            var view = View.WaveformView().Width(240).Height(112).Build();
            view.SetFailed("The file is not a WAVE file.");
            return view;
        }

        private WaveformView NoCaption()
        {
            WaveformView view = Loaded(_sample);
            view.ShowCaption = false;
            return view;
        }

        private void ShowPlayback()
        {
            _play.Text = _player.IsPlaying ? "Pause" : "Play";
            _play.Enabled = _player.State is AudioPlayerState.Paused or AudioPlayerState.Playing;
        }
    }
}
