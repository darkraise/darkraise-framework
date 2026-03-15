namespace Darkraise.AutomationApp.Ocr.Uploaders;

public interface IImageUploader
{
    Task<string> UploadAsync(string base64Image);
}
