using Darkraise.AutomationHelper.Models;

namespace Darkraise.AutomationHelper.Services;

public interface IInputRecordingService : IDisposable
{
    bool IsRecording { get; }
    bool IsPaused { get; }
    event Action<RecordedAction>? ActionRecorded;
    void Start(RecordingOptions options);
    void Pause();
    void Resume();
    void Stop();
}
