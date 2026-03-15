using System.IO;
using System.Text;
using System.Windows.Input;
using System.Windows.Threading;
using Darkraise.Automation.Os;
using Darkraise.Automation.Types;
using Darkraise.WpfEx;
using AutoMouse = Darkraise.Automation.Input.Mouse;

namespace Darkraise.WpfDemo.ViewModels;

public class SoundMediaDemoViewModel : DarkraiseScreen
{
    // --- Volume ---
    private double _volumeLevel;
    private bool _isMuted;
    private string _volumeStatus = "";
    private bool _isVolumePolling;

    // --- Sound ---
    private int _beepFrequency = 800;
    private int _beepDuration = 200;
    private string _soundStatus = "";

    // --- TTS ---
    private string _ttsText = "Hello from Darkraise Framework!";
    private bool _ttsAsync = true;

    // --- OSD ---
    private string _osdText = "Darkraise OSD Demo";
    private int _osdDuration = 3000;
    private int _selectedOsdPositionIndex;
    private string _osdStatus = "";

    // --- Print ---
    private string _printOutput = "";
    private string _printInput = "Hello from Print.It!";

    private DispatcherTimer? _volumeTimer;
    private Osd? _currentOsd;
    private StringWriter? _printWriter;

    public SoundMediaDemoViewModel()
    {
        DisplayName = "Sound & Media";
    }

    // ========== Volume Control ==========

    public double VolumeLevel
    {
        get => _volumeLevel;
        set
        {
            if (Set(ref _volumeLevel, value))
            {
                try
                {
                    Sound.SetVolume((float)(value / 100.0));
                }
                catch { /* ignore */ }
            }
        }
    }

    public bool IsMuted
    {
        get => _isMuted;
        set
        {
            if (Set(ref _isMuted, value))
            {
                try
                {
                    Sound.IsMuted = value;
                }
                catch { /* ignore */ }
            }
        }
    }

    public string VolumeStatus
    {
        get => _volumeStatus;
        set => Set(ref _volumeStatus, value);
    }

    public bool IsVolumePolling
    {
        get => _isVolumePolling;
        set => Set(ref _isVolumePolling, value);
    }

    public ICommand RefreshVolumeCommand => new RelayCommand(RefreshVolume);
    public ICommand ToggleVolumePollingCommand => new RelayCommand(ToggleVolumePolling);

    private void RefreshVolume()
    {
        try
        {
            _volumeLevel = Sound.GetVolume() * 100.0;
            NotifyOfPropertyChange(nameof(VolumeLevel));
            _isMuted = Sound.IsMuted;
            NotifyOfPropertyChange(nameof(IsMuted));
            VolumeStatus = $"Volume: {_volumeLevel:F0}%  Muted: {_isMuted}";
        }
        catch (Exception ex)
        {
            VolumeStatus = $"Error: {ex.Message}";
        }
    }

    private void ToggleVolumePolling()
    {
        if (_volumeTimer != null)
        {
            _volumeTimer.Stop();
            _volumeTimer = null;
            IsVolumePolling = false;
            return;
        }

        IsVolumePolling = true;
        _volumeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _volumeTimer.Tick += (_, _) => RefreshVolume();
        _volumeTimer.Start();
        RefreshVolume();
    }

    // ========== Sound Playback ==========

    public int BeepFrequency
    {
        get => _beepFrequency;
        set => Set(ref _beepFrequency, value);
    }

    public int BeepDuration
    {
        get => _beepDuration;
        set => Set(ref _beepDuration, value);
    }

    public string SoundStatus
    {
        get => _soundStatus;
        set => Set(ref _soundStatus, value);
    }

    public ICommand PlaySystemSoundCommand => new RelayCommand<string>(PlaySystemSound);
    public ICommand BeepCommand => new RelayCommand(DoBeep);
    public ICommand StopSoundCommand => new RelayCommand(DoStopSound);

    private void PlaySystemSound(string? type)
    {
        try
        {
            if (Enum.TryParse<SystemSoundType>(type, out var soundType))
            {
                Sound.PlaySystemSound(soundType);
                SoundStatus = $"Played: {soundType}";
            }
        }
        catch (Exception ex)
        {
            SoundStatus = $"Error: {ex.Message}";
        }
    }

    private void DoBeep()
    {
        try
        {
            Task.Run(() => Sound.Beep(BeepFrequency, BeepDuration));
            SoundStatus = $"Beep: {BeepFrequency}Hz for {BeepDuration}ms";
        }
        catch (Exception ex)
        {
            SoundStatus = $"Error: {ex.Message}";
        }
    }

    private void DoStopSound()
    {
        try
        {
            Sound.Stop();
            SoundStatus = "Sound stopped.";
        }
        catch (Exception ex)
        {
            SoundStatus = $"Error: {ex.Message}";
        }
    }

    // ========== Text-to-Speech ==========

    public string TtsText
    {
        get => _ttsText;
        set => Set(ref _ttsText, value);
    }

    public bool TtsAsync
    {
        get => _ttsAsync;
        set => Set(ref _ttsAsync, value);
    }

    public ICommand SpeakCommand => new RelayCommand(DoSpeak);

    private void DoSpeak()
    {
        if (string.IsNullOrWhiteSpace(TtsText)) return;

        try
        {
            Sound.Speak(TtsText, async: TtsAsync);
            SoundStatus = $"Speaking{(TtsAsync ? " (async)" : "")}: \"{TtsText}\"";
        }
        catch (Exception ex)
        {
            SoundStatus = $"TTS Error: {ex.Message}";
        }
    }

    // ========== On-Screen Display ==========

    public string OsdText
    {
        get => _osdText;
        set => Set(ref _osdText, value);
    }

    public int OsdDuration
    {
        get => _osdDuration;
        set => Set(ref _osdDuration, value);
    }

    public int SelectedOsdPositionIndex
    {
        get => _selectedOsdPositionIndex;
        set => Set(ref _selectedOsdPositionIndex, value);
    }

    public string[] OsdPositions { get; } = Enum.GetNames<OsdPosition>();

    public string OsdStatus
    {
        get => _osdStatus;
        set => Set(ref _osdStatus, value);
    }

    public ICommand ShowOsdTextCommand => new RelayCommand(DoShowOsdText);
    public ICommand ShowOsdRectCommand => new RelayCommand(DoShowOsdRect);
    public ICommand HideOsdCommand => new RelayCommand(DoHideOsd);

    private void DoShowOsdText()
    {
        try
        {
            _currentOsd?.Dispose();
            var position = Enum.Parse<OsdPosition>(OsdPositions[SelectedOsdPositionIndex]);
            _currentOsd = Osd.ShowText(OsdText, OsdDuration, position);
            OsdStatus = $"Showing OSD text at {position} for {OsdDuration}ms";
        }
        catch (Exception ex)
        {
            OsdStatus = $"Error: {ex.Message}";
        }
    }

    private void DoShowOsdRect()
    {
        try
        {
            _currentOsd?.Dispose();
            var pos = AutoMouse.Position;
            var rect = new AutoRect(pos.X - 50, pos.Y - 50, 100, 100);
            _currentOsd = Osd.ShowRect(rect, OsdDuration);
            OsdStatus = $"Showing OSD rect at ({rect.Left},{rect.Top}) {rect.Width}x{rect.Height}";
        }
        catch (Exception ex)
        {
            OsdStatus = $"Error: {ex.Message}";
        }
    }

    private void DoHideOsd()
    {
        _currentOsd?.Hide();
        _currentOsd?.Dispose();
        _currentOsd = null;
        OsdStatus = "OSD hidden.";
    }

    // ========== Print Output ==========

    public string PrintOutput
    {
        get => _printOutput;
        set => Set(ref _printOutput, value);
    }

    public string PrintInput
    {
        get => _printInput;
        set => Set(ref _printInput, value);
    }

    public ICommand SetupPrintRedirectCommand => new RelayCommand(SetupPrintRedirect);
    public ICommand PrintItCommand => new RelayCommand(DoPrintIt);
    public ICommand PrintWarningCommand => new RelayCommand(DoPrintWarning);
    public ICommand PrintErrorCommand => new RelayCommand(DoPrintError);
    public ICommand ClearPrintCommand => new RelayCommand(DoClearPrint);

    private void SetupPrintRedirect()
    {
        _printWriter = new StringWriter();
        Print.SetOutput(_printWriter);
        PrintOutput = "(Print output redirected. Use the buttons below.)\n";
    }

    private void FlushPrintWriter()
    {
        if (_printWriter != null)
        {
            System.Windows.Application.Current.Dispatcher.Invoke(() =>
            {
                PrintOutput = _printWriter.ToString();
            });
        }
    }

    private void DoPrintIt()
    {
        if (_printWriter == null) SetupPrintRedirect();
        Print.It(PrintInput);
        FlushPrintWriter();
    }

    private void DoPrintWarning()
    {
        if (_printWriter == null) SetupPrintRedirect();
        Print.Warning(PrintInput);
        FlushPrintWriter();
    }

    private void DoPrintError()
    {
        if (_printWriter == null) SetupPrintRedirect();
        Print.Error(PrintInput);
        FlushPrintWriter();
    }

    private void DoClearPrint()
    {
        _printWriter?.Dispose();
        _printWriter = new StringWriter();
        Print.SetOutput(_printWriter);
        PrintOutput = "";
    }

    // ========== Lifecycle ==========

    protected override async Task OnDeactivateAsync(bool close, CancellationToken cancellationToken)
    {
        if (close)
        {
            _volumeTimer?.Stop();
            _volumeTimer = null;

            _currentOsd?.Dispose();
            _currentOsd = null;

            Print.ResetOutput();
            _printWriter?.Dispose();
            _printWriter = null;
        }

        await base.OnDeactivateAsync(close, cancellationToken);
    }
}
