using Darkraise.Win32UI.Automation.Ocr;
using Darkraise.Win32UI.AutomationApp.Ocr.Uploaders;
using Darkraise.Win32UI.AutomationApp.Options;

namespace Darkraise.Win32UI.AutomationApp.Ocr;

public class OcrEngines
{
    public IOcrEngine? Tesseract { get; set; }
    public IOcrEngine? Microsoft { get; set; }
    public IOcrEngine? Azure { get; set; }

    public OcrEngines() { }

    public OcrEngines(AutomationOcrOptions options)
    {
        if (!string.IsNullOrEmpty(options.AzureVisionEndpoint) && !string.IsNullOrEmpty(options.AzureVisionKey))
        {
            IImageUploader? uploader = null;
            if (
                !string.IsNullOrEmpty(options.CloudinaryApiKey)
                && !string.IsNullOrEmpty(options.CloudinaryApiSecret)
                && !string.IsNullOrEmpty(options.CloudinaryUploadUrl)
            )
            {
                uploader = new CloudinaryUploader(
                    options.CloudinaryApiKey,
                    options.CloudinaryApiSecret,
                    options.CloudinaryUploadUrl
                );
            }

            if (uploader != null)
            {
                Azure = new DarkraiseAzureVisionEngine(options.AzureVisionEndpoint, options.AzureVisionKey, uploader);
            }
        }
    }
}
