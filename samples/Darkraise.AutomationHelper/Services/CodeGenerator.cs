using System.Text;
using Darkraise.AutomationHelper.Models;
using Darkraise.Win32UI.Automation.Elements;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;

namespace Darkraise.AutomationHelper.Services;

public class CodeGenerator : ICodeGenerator
{
    public string GenerateWindowFind(WindowHandle window)
    {
        var sb = new StringBuilder();
        var className = EscapeString(window.ClassName);
        var name = EscapeString(window.Name);
        var programName = window.ProgramName;

        sb.AppendLine("using Darkraise.Win32UI.Automation.Windows;");
        sb.AppendLine();

        if (!string.IsNullOrEmpty(programName))
            sb.AppendLine($"var wnd = WindowHandle.Find(\"{name}\", \"{className}\", \"{EscapeString(programName)}\");");
        else if (!string.IsNullOrEmpty(className))
            sb.AppendLine($"var wnd = WindowHandle.Find(\"{name}\", \"{className}\");");
        else
            sb.AppendLine($"var wnd = WindowHandle.Find(\"{name}\");");

        return sb.ToString();
    }

    public string GenerateWindowWait(WindowHandle window, double timeoutSeconds = 5)
    {
        var sb = new StringBuilder();
        var className = EscapeString(window.ClassName);
        var name = EscapeString(window.Name);
        var programName = window.ProgramName;

        sb.AppendLine("using Darkraise.Win32UI.Automation.Windows;");
        sb.AppendLine();

        if (!string.IsNullOrEmpty(programName))
            sb.AppendLine(
                $"var wnd = WindowHandle.Wait({timeoutSeconds}, \"{name}\", \"{className}\", \"{EscapeString(programName)}\");"
            );
        else if (!string.IsNullOrEmpty(className))
            sb.AppendLine($"var wnd = WindowHandle.Wait({timeoutSeconds}, \"{name}\", \"{className}\");");
        else
            sb.AppendLine($"var wnd = WindowHandle.Wait({timeoutSeconds}, \"{name}\");");

        return sb.ToString();
    }

    public string GenerateElementFind(WindowHandle parentWindow, UIElement element)
    {
        var sb = new StringBuilder();
        sb.AppendLine("using Darkraise.Win32UI.Automation.Elements;");
        sb.AppendLine("using Darkraise.Win32UI.Automation.Windows;");
        sb.AppendLine();

        // Generate window find first
        var className = EscapeString(parentWindow.ClassName);
        var windowName = EscapeString(parentWindow.Name);
        sb.AppendLine($"var wnd = WindowHandle.Find(\"{windowName}\", \"{className}\");");

        // Generate element finder
        sb.Append("var elm = new UIElementFinder(wnd)");

        var role = element.Role;
        if (role != ElementRole.None)
            sb.Append($"\n    .WithRole(ElementRole.{role})");

        var name = element.Name;
        if (!string.IsNullOrEmpty(name))
            sb.Append($"\n    .WithName(\"{EscapeString(name)}\")");

        sb.AppendLine("\n    .Find();");

        return sb.ToString();
    }

    public string GenerateElementCode(
        WindowSearchConfig windowConfig,
        ElementSearchConfig config,
        ElementAction action,
        FunctionFormat format
    )
    {
        var sb = new StringBuilder();

        // --- Usings ---
        sb.AppendLine("using Darkraise.Win32UI.Automation.Elements;");
        sb.AppendLine("using Darkraise.Win32UI.Automation.Windows;");
        sb.AppendLine();

        // --- Window find ---
        bool hasWindowConfig = windowConfig.UseName || windowConfig.UseClassName || windowConfig.UseProgramName;
        if (hasWindowConfig)
        {
            AppendWindowFindCode(sb, windowConfig);
            sb.AppendLine();
        }

        // --- UIElementFinder chain ---
        // For the Finder format, emit a typed variable; otherwise use var
        bool isFinder = format == FunctionFormat.Finder;
        bool isFindAll = format == FunctionFormat.FindAll;

        var wndArg = hasWindowConfig ? "wnd" : "WindowHandle.Active";

        if (isFinder)
        {
            sb.Append($"var finder = new UIElementFinder({wndArg})");
        }
        else if (isFindAll)
        {
            sb.Append($"var finder = new UIElementFinder({wndArg})");
        }
        else
        {
            sb.Append($"var finder = new UIElementFinder({wndArg})");
        }

        // Element search criteria
        if (config.UseRole && config.Role.HasValue && config.Role.Value != ElementRole.None)
            sb.Append($"\n    .WithRole(ElementRole.{config.Role.Value})");

        if (config.UseName && !string.IsNullOrEmpty(config.Name))
            sb.Append($"\n    .WithName(\"{EscapeString(config.Name)}\")");

        if (config.UseValue && !string.IsNullOrEmpty(config.Value))
            sb.Append($"\n    .WithValue(\"{EscapeString(config.Value)}\")");

        if (config.MaxDepth != 20)
            sb.Append($"\n    .MaxDepth({config.MaxDepth})");

        // Terminal call based on format
        switch (format)
        {
            case FunctionFormat.Find:
                sb.AppendLine(";");
                sb.AppendLine("var elm = finder.Find();");
                break;

            case FunctionFormat.Wait:
                sb.AppendLine(";");
                sb.AppendLine($"var elm = finder.Wait({windowConfig.WaitTimeout});");
                break;

            case FunctionFormat.FindAll:
                sb.AppendLine(";");
                sb.AppendLine("var elements = finder.FindAll();");
                break;

            case FunctionFormat.Finder:
                sb.AppendLine(";");
                break;
        }

        // --- Action ---
        if (format != FunctionFormat.FindAll && format != FunctionFormat.Finder && action != ElementAction.Find)
        {
            var elmVar = format == FunctionFormat.Wait ? "elm" : "elm";
            sb.AppendLine();
            AppendActionCode(sb, elmVar, action);
        }

        return sb.ToString();
    }

    public string GenerateScreenCapture(AutoRect rect)
    {
        var sb = new StringBuilder();
        sb.AppendLine("using Darkraise.Win32UI.Automation.Screen;");
        sb.AppendLine("using Darkraise.Win32UI.Automation.Types;");
        sb.AppendLine();
        sb.AppendLine(
            $"var image = ScreenCapture.CaptureScreen(AutoRect.FromXYWH({rect.Left}, {rect.Top}, {rect.Width}, {rect.Height}));"
        );

        return sb.ToString();
    }

    public string GenerateWindowCapture(WindowHandle window)
    {
        var sb = new StringBuilder();
        var className = EscapeString(window.ClassName);
        var name = EscapeString(window.Name);

        sb.AppendLine("using Darkraise.Win32UI.Automation.Screen;");
        sb.AppendLine("using Darkraise.Win32UI.Automation.Windows;");
        sb.AppendLine();
        sb.AppendLine($"var wnd = WindowHandle.Find(\"{name}\", \"{className}\");");
        sb.AppendLine("var image = ScreenCapture.CaptureWindow(wnd);");

        return sb.ToString();
    }

    public string GenerateGetPixel(int x, int y)
    {
        var sb = new StringBuilder();
        sb.AppendLine("using Darkraise.Win32UI.Automation.Screen;");
        sb.AppendLine();
        sb.AppendLine($"var argb = ScreenCapture.GetPixel({x}, {y});");
        sb.AppendLine($"var color = PixelColor.FromArgb((int)argb);");

        return sb.ToString();
    }

    public string GenerateWindowCode(WindowSearchConfig config, ControlSearchConfig? controlConfig, FunctionFormat format)
    {
        var sb = new StringBuilder();

        sb.AppendLine("using Darkraise.Win32UI.Automation.Windows;");
        sb.AppendLine();

        // Resolve name/className/programName based on Use* flags
        var name = config.UseName && !string.IsNullOrEmpty(config.Name) ? $"\"{EscapeString(config.Name)}\"" : null;

        var className =
            config.UseClassName && !string.IsNullOrEmpty(config.ClassName) ? $"\"{EscapeString(config.ClassName)}\"" : null;

        var programName =
            config.UseProgramName && !string.IsNullOrEmpty(config.ProgramName) ? $"\"{EscapeString(config.ProgramName)}\"" : null;

        var flags = config.FindHiddenToo ? "FindWindowOptions.HiddenToo" : null;

        switch (format)
        {
            case FunctionFormat.Find:
            {
                var args = BuildWindowArgs([name, className, programName, flags]);
                sb.AppendLine($"var wnd = WindowHandle.Find({args});");
                break;
            }

            case FunctionFormat.Wait:
            {
                var timeout = config.WaitTimeout.ToString("G", System.Globalization.CultureInfo.InvariantCulture);
                var args = BuildWindowArgs([name, className, programName, flags]);
                sb.AppendLine($"var wnd = WindowHandle.Wait({timeout}, {args});");
                break;
            }

            case FunctionFormat.FindAll:
            {
                var args = BuildWindowArgs([name, className, programName, flags]);
                sb.AppendLine($"var windows = WindowHandle.FindAll({args});");
                break;
            }

            case FunctionFormat.Finder:
            {
                var args = BuildWindowArgs([name, className, programName, flags]);
                sb.AppendLine($"var finder = new WindowFinder({args});");
                sb.AppendLine("var wnd = finder.Find();");
                break;
            }
        }

        // Control (child window) search
        if (controlConfig is not null && format != FunctionFormat.FindAll)
        {
            var ctrlName =
                controlConfig.UseName && !string.IsNullOrEmpty(controlConfig.Name)
                    ? $"\"{EscapeString(controlConfig.Name)}\""
                    : null;

            var ctrlClassName =
                controlConfig.UseClassName && !string.IsNullOrEmpty(controlConfig.ClassName)
                    ? $"\"{EscapeString(controlConfig.ClassName)}\""
                    : null;

            var ctrlId =
                controlConfig.UseControlId && controlConfig.ControlId.HasValue ? controlConfig.ControlId.Value.ToString() : null;

            var ctrlFlags = controlConfig.FindHiddenToo ? "FindWindowOptions.HiddenToo" : null;

            var ctrlArgs = BuildWindowArgs([ctrlName, ctrlClassName, ctrlId, ctrlFlags]);
            sb.AppendLine($"var ctrl = wnd.Child({ctrlArgs});");
        }

        return sb.ToString();
    }

    // Builds a parameter list from nullable argument strings.
    // Trailing nulls are stripped; interior nulls become the literal "null".
    static string BuildWindowArgs(string?[] args)
    {
        // Find the last non-null argument to know where to stop
        int lastNonNull = -1;
        for (int i = args.Length - 1; i >= 0; i--)
        {
            if (args[i] is not null)
            {
                lastNonNull = i;
                break;
            }
        }

        if (lastNonNull < 0)
            return "";

        var parts = new string[lastNonNull + 1];
        for (int i = 0; i <= lastNonNull; i++)
            parts[i] = args[i] ?? "null";

        return string.Join(", ", parts);
    }

    static void AppendWindowFindCode(StringBuilder sb, WindowSearchConfig config)
    {
        // Build args list — only include fields that are checked and non-empty
        var name = config.UseName && !string.IsNullOrEmpty(config.Name) ? $"\"{EscapeString(config.Name)}\"" : "null";

        var className =
            config.UseClassName && !string.IsNullOrEmpty(config.ClassName) ? $"\"{EscapeString(config.ClassName)}\"" : "null";

        var programName =
            config.UseProgramName && !string.IsNullOrEmpty(config.ProgramName) ? $"\"{EscapeString(config.ProgramName)}\"" : null;

        var hiddenFlag = config.FindHiddenToo ? ", FindWindowOptions.HiddenToo" : "";

        if (programName is not null)
            sb.AppendLine($"var wnd = WindowHandle.Find({name}, {className}, {programName}{hiddenFlag});");
        else if (hiddenFlag.Length > 0)
            sb.AppendLine($"var wnd = WindowHandle.Find({name}, {className}{hiddenFlag});");
        else
        {
            // Trim trailing null args for cleaner output
            if (className == "null" && name != "null")
                sb.AppendLine($"var wnd = WindowHandle.Find({name});");
            else
                sb.AppendLine($"var wnd = WindowHandle.Find({name}, {className});");
        }
    }

    static void AppendActionCode(StringBuilder sb, string elmVar, ElementAction action)
    {
        var line = action switch
        {
            ElementAction.Invoke => $"{elmVar}?.Invoke();",
            ElementAction.MouseClick => $"{elmVar}?.Click();",
            ElementAction.MouseRightClick => $"{elmVar}?.RightClick();",
            ElementAction.DoubleClick => $"{elmVar}?.DoubleClick();",
            ElementAction.SetValue => $"{elmVar}?.SetValue(value);",
            ElementAction.Focus => $"{elmVar}?.Focus();",
            ElementAction.Select => $"{elmVar}?.Select();",
            ElementAction.Expand => $"{elmVar}?.Expand();",
            ElementAction.Collapse => $"{elmVar}?.Collapse();",
            ElementAction.Toggle => $"{elmVar}?.Toggle();",
            ElementAction.ScrollIntoView => $"{elmVar}?.ScrollIntoView();",
            _ => "",
        };

        if (!string.IsNullOrEmpty(line))
            sb.AppendLine(line);
    }

    static string EscapeString(string? value)
    {
        if (value is null)
            return "";
        return value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t");
    }
}
