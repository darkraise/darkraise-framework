using Darkraise.AutomationApp.Images;

namespace Darkraise.AutomationApp.Collections;

public interface IImagesCollection : IResolutionBasedCollection<ImageDefinition>
{
    void Add(string imageFile, int diff = 10);
    void Add(string imageFile, string imageKey, int diff = 10);
    void Add(string resolutionKey, string imageFile, string imageKey, int diff = 10, bool isFullScreen = false);
}
