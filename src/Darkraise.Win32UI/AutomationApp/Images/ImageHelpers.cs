using Darkraise.Win32UI.Automation;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;

namespace Darkraise.Win32UI.AutomationApp.Images;

public static class ImageHelpers
{
    public static ImageMatch? FindImage(
        WindowHandle window,
        string imagePath,
        int diff,
        InterruptionToken interruptionToken,
        AutoRect? subRect = null,
        int timeoutInMilliseconds = 0,
        bool throwIfNotFound = false
    )
    {
        var template = ImageLoader.LoadFromFile(imagePath);
        var tolerance = DiffToTolerance(diff);
        ImageMatch? result;
        double elapsed = 0;
        var sleep = InterruptionToken.GetSleepPeriod(timeoutInMilliseconds);
        do
        {
            interruptionToken.WaitForCancelOrPause();
            result = ImageFinder.Find(window, template, subRect, tolerance);
            if (result != null)
                break;

            if (timeoutInMilliseconds <= 0)
                break;

            interruptionToken.Wait(sleep);
            elapsed += sleep;
        } while (result == null && !interruptionToken.IsCancellationRequested && elapsed < timeoutInMilliseconds);

        if (result == null && throwIfNotFound)
            throw new AutomationException($"Image [{imagePath}] not found");

        return result;
    }

    public static ImageMatch? FindOneOfImages(
        IEnumerable<(WindowHandle Window, AutoRect? SubRect, string ImagePath, int Diff)> images,
        InterruptionToken interruptionToken,
        int timeoutInMilliseconds = 0
    )
    {
        ImageMatch? result = null;
        double elapsed = 0;
        var sleepPeriod = InterruptionToken.GetSleepPeriod(timeoutInMilliseconds);
        do
        {
            interruptionToken.WaitForCancelOrPause();
            foreach (var (window, subRect, imagePath, diff) in images)
            {
                result = FindImage(
                    window,
                    imagePath,
                    diff,
                    interruptionToken,
                    subRect,
                    timeoutInMilliseconds: 0,
                    throwIfNotFound: false
                );
                if (result != null)
                    break;
            }

            if (result != null || timeoutInMilliseconds <= 0)
                break;

            interruptionToken.Wait(sleepPeriod);
            elapsed += sleepPeriod;
        } while (result == null && !interruptionToken.IsCancellationRequested && elapsed < timeoutInMilliseconds);

        return result;
    }

    public static bool WaitForImageDisappear(
        WindowHandle window,
        string imagePath,
        int diff,
        InterruptionToken interruptionToken,
        AutoRect? subRect = null,
        int timeoutInMilliseconds = 0
    )
    {
        var template = ImageLoader.LoadFromFile(imagePath);
        var tolerance = DiffToTolerance(diff);
        double elapsed = 0;
        var sleep = InterruptionToken.GetSleepPeriod(timeoutInMilliseconds);
        do
        {
            interruptionToken.WaitForCancelOrPause();
            var result = ImageFinder.Find(window, template, subRect, tolerance);
            if (result == null)
                return true;

            interruptionToken.Wait(sleep);
            elapsed += sleep;
        } while (!interruptionToken.IsCancellationRequested && elapsed < timeoutInMilliseconds);

        return false;
    }

    internal static int DiffToTolerance(int diff) => (int)(diff * 255.0 / 100);
}
