using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>Spec §6: the helpers a host builds its session with.</summary>
public sealed class HostingHelpersTests
{
    [Fact]
    public void ForWindow_FillsEveryMemberFromTheWindow()
    {
        using var window = new Window();
        var settings = new InMemoryEditorSettingsStore();

        var host = EditorHost.ForWindow(window, settings);

        Assert.Same(settings, host.Settings);
        Assert.Same(window, host.DialogHost());
        Assert.NotNull(host.ReportError);
        Assert.NotNull(host.ReportWarning);
        Assert.NotNull(host.PickExportPath);
        Assert.Same(window, host.PerformLayout.Target);
        Assert.Equal(nameof(Window.PerformLayout), host.PerformLayout.Method.Name);
        Assert.Equal(typeof(MessageLoop), host.Post.Method.DeclaringType);
        Assert.Equal(nameof(MessageLoop.BeginInvoke), host.Post.Method.Name);
        Assert.Null(host.FocusedControl());
        Assert.False(host.IsModalOpen());
    }

    [Fact]
    public void ForWindow_LeavesEveryMemberReplaceable()
    {
        using var window = new Window();
        var settings = new InMemoryEditorSettingsStore();
        var errors = new List<string>();

        var host = EditorHost.ForWindow(window, settings) with { ReportError = errors.Add };
        host.ReportError("no disk");

        Assert.Equal(["no disk"], errors);
        Assert.Same(settings, host.Settings);
    }

    [Fact]
    public void ForWindow_AnswersIsModalOpenFromTheWindow()
    {
        using var window = new Window();
        var dialog = new ModalDialog();
        window.Add(dialog);
        dialog.IsOpen = true;

        var host = EditorHost.ForWindow(window, new InMemoryEditorSettingsStore());

        Assert.False(window.HasModalOverlay);
        Assert.False(host.IsModalOpen());
    }

    [Fact]
    public void ForWindow_RefusesANullArgument()
    {
        using var window = new Window();

        Assert.Throws<ArgumentNullException>(() => EditorHost.ForWindow(null!, new InMemoryEditorSettingsStore()));
        Assert.Throws<ArgumentNullException>(() => EditorHost.ForWindow(window, null!));
    }

    [Fact]
    public void TheInMemoryStore_StartsFromEveryDefault_AndRaisesChangedOncePerUpdate()
    {
        var store = new InMemoryEditorSettingsStore();
        int changed = 0;
        store.Changed += (_, _) => changed++;

        Assert.True(store.Current.View.RulersVisible);
        Assert.False(store.Current.View.GridVisible);
        Assert.Empty(store.Current.Shortcuts);
        Assert.Equal(0, changed);

        store.Update(s => s with { View = s.View with { GridVisible = true } });

        Assert.True(store.Current.View.GridVisible);
        Assert.Equal(1, changed);
    }

    [Fact]
    public async Task ClipboardCreate_BuildsAServiceOverTheEngine_AndRefusesANullArgument()
    {
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );

        Assert.NotNull(ClipboardService.Create(engine, () => IntPtr.Zero));
        Assert.Throws<ArgumentNullException>(() => ClipboardService.Create(null!, () => IntPtr.Zero));
        Assert.Throws<ArgumentNullException>(() => ClipboardService.Create(engine, null!));
    }
}
