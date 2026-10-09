namespace Darkraise.Win32UI.Tests.Draml;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Draml;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class DramlTierCG3Tests
{
    public DramlTierCG3Tests() => ThemeManager.Initialize();

    [Fact]
    public void ModalDialog_ScalarsAndContentFooterSlots_Apply()
    {
        var view = DramlView.Parse(
            """
            <View>
              <ModalDialog Title="Confirm" Variant="Destructive" Dismissible="false" ShowCloseButton="false">
                <Content><Label Text="Delete this item?" /></Content>
                <Footer><Button Text="Delete" /></Footer>
              </ModalDialog>
            </View>
            """
        );

        var dialog = Assert.IsType<ModalDialog>(view.Root);
        Assert.Equal("Confirm", dialog.Title);
        Assert.Equal(SemanticVariant.Destructive, dialog.Variant);
        Assert.False(dialog.Dismissible);
        Assert.False(dialog.ShowCloseButton);
        Assert.IsType<Label>(dialog.Content); // Content slot built the child
        Assert.IsType<Button>(dialog.Footer); // Footer slot built the child
    }

    [Fact]
    public void AlertDialog_ScalarsAndConfirmInput_Apply()
    {
        var view = DramlView.Parse(
            """
            <View>
              <AlertDialog
                Title="Delete file"
                Message="This permanently deletes report.xlsx."
                ConfirmText="Delete file"
                CancelText="Keep"
                BadgeIcon="CircleAlert"
                Variant="Warning"
                TypeToConfirm="report.xlsx"
                ContentAlignment="Center" />
            </View>
            """
        );

        var alert = Assert.IsType<AlertDialog>(view.Root);
        Assert.Equal("Delete file", alert.Title);
        Assert.Equal("This permanently deletes report.xlsx.", alert.Message);
        Assert.Equal("Delete file", alert.ConfirmText);
        Assert.Equal("Keep", alert.CancelText);
        Assert.Equal(IconKind.CircleAlert, alert.BadgeIcon);
        Assert.Equal(SemanticVariant.Warning, alert.Variant);
        Assert.Equal(AlertDialog.AlertContentAlignment.Center, alert.ContentAlignment);
        Assert.NotNull(alert.ConfirmInput); // type-to-confirm input materialized from markup
    }

    [Fact]
    public void DockPane_ScalarsAndContentSlot_Apply()
    {
        var view = DramlView.Parse(
            """
            <View>
              <DockPane Edge="Bottom" Extent="240" MinExtent="120" MaxExtent="400" ShowResizeGrip="true" Title="Inspector">
                <Content><Label Text="Docked body" /></Content>
              </DockPane>
            </View>
            """
        );

        var pane = Assert.IsType<DockPane>(view.Root);
        Assert.Equal(DockEdge.Bottom, pane.Edge);
        Assert.Equal(240, pane.Extent);
        Assert.Equal(120, pane.MinExtent);
        Assert.Equal(400, pane.MaxExtent);
        Assert.True(pane.ShowResizeGrip);
        Assert.Equal("Inspector", pane.Title);
        Assert.IsType<Label>(pane.Content); // Content slot wrapped in the internal ScrollViewer
    }

    [Fact]
    public void Resizable_ScalarsAndPanelSlots_Apply()
    {
        var view = DramlView.Parse(
            """
            <View>
              <Resizable Orientation="Vertical" HandleSize="6" ShowGrip="false">
                <Panel Size="30"><Label Text="Top" /></Panel>
                <Panel Size="70"><Label Text="Bottom" /></Panel>
              </Resizable>
            </View>
            """
        );

        var resizable = Assert.IsType<Resizable>(view.Root);
        Assert.Equal(Orientation.Vertical, resizable.Orientation);
        Assert.Equal(6, resizable.HandleSize);
        Assert.False(resizable.ShowGrip);
        Assert.Equal(2, resizable.PanelCountForTest); // both <Panel> slots reached AddPanel
        Assert.Equal(1, resizable.HandleCountForTest); // one divider between the pair
        Assert.IsType<Label>(resizable.Left);
        Assert.IsType<Label>(resizable.Right);
    }
}
