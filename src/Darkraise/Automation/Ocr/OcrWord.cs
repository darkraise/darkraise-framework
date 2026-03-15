using Darkraise.Automation.Types;

namespace Darkraise.Automation.Ocr;

public readonly record struct OcrWord(string Separator, string Text, AutoRect Rect, double Scale);
