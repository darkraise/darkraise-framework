namespace Darkraise.AutomationHelper.Models;

public class RecordingOptions : DarkraisePropertyChangedBase
{
    bool _recordKeys = true;
    bool _textMode = true;
    bool _recordMouseClicks = true;
    bool _recordMouseWheel;
    bool _recordMouseDrag;
    bool _recordMouseMovement;
    bool _autoInsertWindowContext = true;
    MousePositionMode _mousePositionMode = MousePositionMode.Screen;

    public bool RecordKeys
    {
        get => _recordKeys;
        set => Set(ref _recordKeys, value);
    }

    public bool TextMode
    {
        get => _textMode;
        set => Set(ref _textMode, value);
    }

    public bool RecordMouseClicks
    {
        get => _recordMouseClicks;
        set => Set(ref _recordMouseClicks, value);
    }

    public bool RecordMouseWheel
    {
        get => _recordMouseWheel;
        set => Set(ref _recordMouseWheel, value);
    }

    public bool RecordMouseDrag
    {
        get => _recordMouseDrag;
        set => Set(ref _recordMouseDrag, value);
    }

    public bool RecordMouseMovement
    {
        get => _recordMouseMovement;
        set => Set(ref _recordMouseMovement, value);
    }

    public bool AutoInsertWindowContext
    {
        get => _autoInsertWindowContext;
        set => Set(ref _autoInsertWindowContext, value);
    }

    public MousePositionMode MousePositionMode
    {
        get => _mousePositionMode;
        set => Set(ref _mousePositionMode, value);
    }
}
