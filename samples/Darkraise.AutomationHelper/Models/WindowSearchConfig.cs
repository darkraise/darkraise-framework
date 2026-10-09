using Darkraise.Win32UI.Automation.Windows;

namespace Darkraise.AutomationHelper.Models;

public class WindowSearchConfig : DarkraisePropertyChangedBase
{
    string _name = "";
    string _className = "";
    string _programName = "";
    double _waitTimeout = 5.0;
    bool _findHiddenToo;
    bool _useName = true;
    bool _useClassName = true;
    bool _useProgramName = true;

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

    public string ProgramName
    {
        get => _programName;
        set
        {
            if (Set(ref _programName, value))
                Changed?.Invoke();
        }
    }

    public double WaitTimeout
    {
        get => _waitTimeout;
        set
        {
            if (Set(ref _waitTimeout, value))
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

    public bool UseProgramName
    {
        get => _useProgramName;
        set
        {
            if (Set(ref _useProgramName, value))
                Changed?.Invoke();
        }
    }

    public void PopulateFrom(WindowHandle wnd)
    {
        Name = wnd.Name ?? "";
        ClassName = wnd.ClassName ?? "";
        ProgramName = wnd.ProgramName ?? "";
        UseName = !string.IsNullOrEmpty(Name);
        UseClassName = !string.IsNullOrEmpty(ClassName);
        UseProgramName = !string.IsNullOrEmpty(ProgramName);
    }
}
