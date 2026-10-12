using System.Reflection;
using Darkraise.Win32UI.Automation.Ocr;
using Darkraise.Win32UI.Automation.Screen;

namespace Darkraise.Win32UI.Tests.Automation;

public class CaptureOptionsParameterTests
{
    [Fact]
    public void EveryPublicCaptureOptionsParameter_IsNamedForItsType()
    {
        var names = new[] { typeof(ScreenCapture), typeof(ImageFinder), typeof(OcrFinder) }
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static))
            .SelectMany(m => m.GetParameters())
            .Where(p => p.ParameterType == typeof(CaptureOptions))
            .Select(p => p.Name!)
            .Distinct()
            .Order()
            .ToArray();

        Assert.Equal(new[] { "captureOptions", "options" }, names);
    }
}
