using Darkraise.Automation.Elements;
using Darkraise.Automation.Types;
using Darkraise.Automation.Windows;
using Darkraise.AutomationHelper.Models;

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
