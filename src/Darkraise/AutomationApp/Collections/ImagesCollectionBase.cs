using Darkraise.AutomationApp.Images;
using Darkraise.Extensions;

namespace Darkraise.AutomationApp.Collections;

public abstract class ImagesCollectionBase : ResolutionBasedCollection<ImageDefinition>, IImagesCollection
{
    private static readonly char[] _pathDelimiters = ['\\'];
    protected abstract string ImageRelativePath { get; }
    protected string ImageAbsolutePath => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, ImageRelativePath);

    protected ImagesCollectionBase()
    {
        ScanImages();
    }

    public void Add(string imageFile, string imageKey, int diff = 10)
    {
        Add(imageKey, new ImageDefinition { Image = imageFile, Diff = diff });
    }

    public void Add(string imageFile, int diff = 10)
    {
        var imageKey = Path.GetFileNameWithoutExtension(imageFile);
        Add(imageFile, imageKey, diff);
    }

    public void Add(string resolutionKey, string imageFile, string imageKey, int diff = 10, bool isFullScreen = false)
    {
        Add(resolutionKey, imageKey, new ImageDefinition { Image = imageFile, Diff = diff }, isFullScreen);
    }

    protected virtual void ScanImages()
    {
        var availableResolutionKeys =
            typeof(ResolutionKeys)
                .GetFields()
                .Select(field => field.GetValue(null)?.ToString())
                .Where(resolutionKey => !string.IsNullOrEmpty(resolutionKey))
                .Select(x => x!)
                .ToList() ?? [];

        var files = Directory.GetFiles(ImageAbsolutePath, "*.png", SearchOption.AllDirectories);
        var images = files.Select(file =>
        {
            var resolutionKey = availableResolutionKeys.FirstOrDefault(rk => file.Contains(rk));
            var isFullScreen = false;
            var fileNameWithExtension = Path.GetFileName(file);
            var fileName = Path.GetFileNameWithoutExtension(file);
            var keyPrefix = "";
            if (resolutionKey != null)
            {
                var (_, _, relativeFile) = file.Partition(resolutionKey);
                var relativeFileSegments = relativeFile.Split(_pathDelimiters, StringSplitOptions.RemoveEmptyEntries);
                if (relativeFileSegments.Length > 1)
                {
                    isFullScreen = relativeFileSegments[0].Equals("F", StringComparison.OrdinalIgnoreCase);
                }

                keyPrefix = string.Join(
                    "_",
                    relativeFileSegments.Skip(1).Where(x => x != fileNameWithExtension)
                );
            }

            return new
            {
                Key = string.IsNullOrEmpty(keyPrefix) ? fileName : $"{keyPrefix}_{fileName}",
                Image = file,
                ResolutionKey = resolutionKey,
                IsFullScreen = isFullScreen,
            };
        });

        foreach (var image in images)
        {
            if (string.IsNullOrEmpty(image.ResolutionKey))
            {
                Add(image.Image, image.Key);
                continue;
            }

            Add(image.ResolutionKey, image.Image, image.Key, isFullScreen: image.IsFullScreen);
        }
    }
}
