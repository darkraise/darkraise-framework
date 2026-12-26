namespace Darkraise.Win32UI.Automation.Ocr;

/// <summary>A language an engine can read.</summary>
/// <param name="Tag">What the engine is told to read it, such as <c>en-US</c>.</param>
/// <param name="Name">Its name for people, in the language of Windows.</param>
public sealed record OcrLanguage(string Tag, string Name);
