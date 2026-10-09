using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.Win32UI.Automation.Ocr;

public interface IOcrEngine
{
    OcrWord[] Recognize(byte[] pngImageData, double scale);

    static AutoRect PolyToRect(int x1, int y1, int x2, int y2, int x3, int y3, int x4, int y4)
    {
        var left = Math.Min(Math.Min(x1, x2), Math.Min(x3, x4));
        var top = Math.Min(Math.Min(y1, y2), Math.Min(y3, y4));
        var right = Math.Max(Math.Max(x1, x2), Math.Max(x3, x4));
        var bottom = Math.Max(Math.Max(y1, y2), Math.Max(y3, y4));
        return new AutoRect(left, top, right, bottom);
    }
}
