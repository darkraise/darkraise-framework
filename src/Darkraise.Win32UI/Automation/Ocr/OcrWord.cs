using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.Win32UI.Automation.Ocr;

public readonly record struct OcrWord(string Separator, string Text, AutoRect Rect, double Scale);
