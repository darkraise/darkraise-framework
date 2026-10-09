using Darkraise.AutomationHelper.Models;
using Darkraise.Win32UI.Automation.Elements;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;

namespace Darkraise.AutomationHelper.Services;

public interface ICodeGenerator
{
    string GenerateWindowFind(WindowHandle window);
    string GenerateWindowWait(WindowHandle window, double timeoutSeconds = 5);
    string GenerateElementFind(WindowHandle parentWindow, UIElement element);
    string GenerateElementCode(
        WindowSearchConfig windowConfig,
        ElementSearchConfig config,
        ElementAction action,
        FunctionFormat format
    );
    string GenerateScreenCapture(AutoRect rect);
    string GenerateWindowCapture(WindowHandle window);
    string GenerateGetPixel(int x, int y);
    string GenerateWindowCode(WindowSearchConfig config, ControlSearchConfig? controlConfig, FunctionFormat format);
}
