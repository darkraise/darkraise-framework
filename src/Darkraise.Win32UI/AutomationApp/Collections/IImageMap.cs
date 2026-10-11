using Darkraise.Win32UI.AutomationApp.Images;

namespace Darkraise.Win32UI.AutomationApp.Collections;

/// <summary>Image definitions looked up by key and, optionally, by resolution.</summary>
public interface IImageMap : IResolutionMap<ImageDefinition>
{
    void Add(string imageFile, int diff = 10);
    void Add(string imageFile, string imageKey, int diff = 10);
    void Add(string resolutionKey, string imageFile, string imageKey, int diff = 10, bool isFullScreen = false);
}
