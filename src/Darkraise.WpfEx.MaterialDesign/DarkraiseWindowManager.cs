using System;
using Caliburn.Micro;

namespace Darkraise.WpfEx.MaterialDesign;

public class DarkraiseWindowManager : WindowManager
{
    public override async Task<bool?> ShowDialogAsync(
        object rootModel,
        object? context = null,
        IDictionary<string, object>? settings = null
    )
    {
        var window = await CreateWindowAsync(rootModel, isDialog: true, context, settings);
        if (window == null)
        {
            return null;
        }
        var hideOwner =
            (settings?.TryGetValue("HideDialogOwner", out var isHideObj) ?? false)
                ? (bool)isHideObj
                : WindowAssist.GetHideDialogOwner(window);
        if (window.Owner != null && !hideOwner)
        {
            WindowAssist.SetIsOverlayOpened(window.Owner, true);
        }

        EventHandler contentRendered = (s, e) =>
        {
            if (window.Owner != null && hideOwner)
            {
                window.Owner.Hide();
            }
        };

        window.ContentRendered += contentRendered;

        var result = window.ShowDialog();

        window.ContentRendered -= contentRendered;

        if (window.Owner != null)
        {
            if (hideOwner)
            {
                window.Owner.Show();
            }
            else
            {
                WindowAssist.SetIsOverlayOpened(window.Owner, false);
            }
        }

        return result;
    }
}
