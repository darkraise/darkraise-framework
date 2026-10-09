namespace Darkraise.Win32UI.AutomationApp.Ocr.Uploaders;

public interface IImageUploader
{
    Task<string> UploadAsync(string base64Image);
}
