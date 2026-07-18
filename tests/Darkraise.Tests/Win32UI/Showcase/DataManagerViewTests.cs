namespace Darkraise.Tests.Win32UI.Showcase;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIShowcase.DataManager;
using Darkraise.Win32UIShowcase.DataManager.ViewModels;
using Darkraise.Win32UIShowcase.DataManager.Views;
using Darkraise.Win32UIShowcase.Shared;

/// <summary>
/// The Northwind admin view built HWND-free with the armed guard (the Settings/Dashboard
/// precedent): custom chrome, the grid populated from the constructor-seeded ViewModel, live
/// filter re-binding, and deterministic teardown. Dialogs/menus need a live window and are
/// runtime-verified.
/// </summary>
[Collection("ThemeManager")]
public class DataManagerViewTests
{
    public DataManagerViewTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static (DataManagerViewModel Vm, DataManagerView View) Build()
    {
        var vm = new DataManagerViewModel();
        var view = new DataManagerView();
        view.Initialize(vm);
        return (vm, view);
    }

    private static void DisposeTreeLikeWindowClose(Control root)
    {
        if (root is ContainerControl container)
            container.DisposeChildren();
        root.Dispose();
    }

    [Fact]
    public void CreateTitleBar_UsesTheGradientN_TileAndAMenu()
    {
        var (_, view) = Build();
        try
        {
            var titleBar = view.CreateTitleBar();
            Assert.False(titleBar.TitleVisible);
            Assert.NotNull(titleBar.Content);
            var mark = Assert.IsType<AppMark>(titleBar.Icon);
            Assert.Equal("N", mark.Letter);
        }
        finally
        {
            DisposeTreeLikeWindowClose(view.Root);
        }
    }

    [Fact]
    public void EmailAndRoleColumns_HaveADisplayFace_ButStayEditable()
    {
        // Retires GAP-2 / deviation #1: the framework DisplayPaint hook lets these render a custom face
        // (mono email / role chip) AND keep their inline editor.
        var (_, view) = Build();
        try
        {
            var cols = view.GridForTest.Columns;
            var email = cols.First(c => c.Header == "Email");
            var role = cols.First(c => c.Header == "Role");

            Assert.NotNull(email.DisplayPaint);
            Assert.True(email.Editable);
            Assert.NotNull(role.DisplayPaint);
            Assert.True(role.Editable);
        }
        finally
        {
            DisposeTreeLikeWindowClose(view.Root);
        }
    }

    [Fact]
    public void Construct_PopulatesTheGrid_WithTheFirstPage()
    {
        var (vm, view) = Build();
        try
        {
            Assert.NotNull(view.GridForTest.ItemsSource);
            Assert.Equal(8, view.GridForTest.ItemsSource!.Count);
            Assert.True(view.GridForTest.ShowSelectionColumn);
            Assert.Equal(vm.PagedUsers.Count, view.GridForTest.ItemsSource.Count);
        }
        finally
        {
            DisposeTreeLikeWindowClose(view.Root);
        }
    }

    [Fact]
    public void Filtering_RepublishesTheGrid()
    {
        var (vm, view) = Build();
        try
        {
            vm.SetStatusFilter((int)UserStatus.Suspended + 1);
            Assert.Equal(4, view.GridForTest.ItemsSource!.Count);
        }
        finally
        {
            DisposeTreeLikeWindowClose(view.Root);
        }
    }

    [Fact]
    public void Paging_RepublishesTheGrid()
    {
        var (vm, view) = Build();
        try
        {
            vm.SetPageSize(16);
            Assert.Equal(16, view.GridForTest.ItemsSource!.Count);
        }
        finally
        {
            DisposeTreeLikeWindowClose(view.Root);
        }
    }

    [Fact]
    public void CardsView_MirrorsTheCurrentPage()
    {
        var (_, view) = Build();
        try
        {
            Assert.Equal(8, view.CardsForTest.Children.Count);
        }
        finally
        {
            DisposeTreeLikeWindowClose(view.Root);
        }
    }

    [Fact]
    public async Task TreeDisposal_DeactivatesTheScreen()
    {
        var (vm, view) = Build();
        await vm.ActivateAsync();

        DisposeTreeLikeWindowClose(view.Root);

        Assert.False(vm.IsActive);
    }
}
