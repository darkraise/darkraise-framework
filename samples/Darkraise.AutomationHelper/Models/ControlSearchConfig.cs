namespace Darkraise.AutomationHelper.Models;

public class ControlSearchConfig : DarkraisePropertyChangedBase
{
    string _name = "";
    string _className = "";
    int? _controlId;
    int _skip;
    bool _findHiddenToo;
    bool _useName;
    bool _useClassName = true;
    bool _useControlId;

    public event Action? Changed;

    public string Name
    {
        get => _name;
        set
        {
            if (Set(ref _name, value))
                Changed?.Invoke();
        }
    }

    public string ClassName
    {
        get => _className;
        set
        {
            if (Set(ref _className, value))
                Changed?.Invoke();
        }
    }

    public int? ControlId
    {
        get => _controlId;
        set
        {
            if (Set(ref _controlId, value))
                Changed?.Invoke();
        }
    }

    public int Skip
    {
        get => _skip;
        set
        {
            if (Set(ref _skip, value))
                Changed?.Invoke();
        }
    }

    public bool FindHiddenToo
    {
        get => _findHiddenToo;
        set
        {
            if (Set(ref _findHiddenToo, value))
                Changed?.Invoke();
        }
    }

    public bool UseName
    {
        get => _useName;
        set
        {
            if (Set(ref _useName, value))
                Changed?.Invoke();
        }
    }

    public bool UseClassName
    {
        get => _useClassName;
        set
        {
            if (Set(ref _useClassName, value))
                Changed?.Invoke();
        }
    }

    public bool UseControlId
    {
        get => _useControlId;
        set
        {
            if (Set(ref _useControlId, value))
                Changed?.Invoke();
        }
    }
}
