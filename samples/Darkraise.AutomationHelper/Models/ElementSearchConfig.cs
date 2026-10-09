using Darkraise.Win32UI.Automation.Elements;

namespace Darkraise.AutomationHelper.Models;

public class ElementSearchConfig : DarkraisePropertyChangedBase
{
    ElementRole? _role;
    string _name = "";
    string _value = "";
    string _description = "";
    int _maxDepth = 20;
    bool _findHiddenToo;
    bool _useRole = true;
    bool _useName = true;
    bool _useValue;
    bool _useDescription;

    public event Action? Changed;

    public ElementRole? Role
    {
        get => _role;
        set
        {
            if (Set(ref _role, value))
                Changed?.Invoke();
        }
    }

    public string Name
    {
        get => _name;
        set
        {
            if (Set(ref _name, value))
                Changed?.Invoke();
        }
    }

    public string Value
    {
        get => _value;
        set
        {
            if (Set(ref _value, value))
                Changed?.Invoke();
        }
    }

    public string Description
    {
        get => _description;
        set
        {
            if (Set(ref _description, value))
                Changed?.Invoke();
        }
    }

    public int MaxDepth
    {
        get => _maxDepth;
        set
        {
            if (Set(ref _maxDepth, value))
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

    public bool UseRole
    {
        get => _useRole;
        set
        {
            if (Set(ref _useRole, value))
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

    public bool UseValue
    {
        get => _useValue;
        set
        {
            if (Set(ref _useValue, value))
                Changed?.Invoke();
        }
    }

    public bool UseDescription
    {
        get => _useDescription;
        set
        {
            if (Set(ref _useDescription, value))
                Changed?.Invoke();
        }
    }

    public void PopulateFrom(UIElement element)
    {
        Role = element.Role;
        Name = element.Name ?? "";
        Value = element.Value ?? "";
        Description = element.Description ?? "";

        UseRole = Role != ElementRole.None;
        UseName = !string.IsNullOrEmpty(Name);
        UseValue = false;
        UseDescription = !UseName && !string.IsNullOrEmpty(Description);
    }
}
