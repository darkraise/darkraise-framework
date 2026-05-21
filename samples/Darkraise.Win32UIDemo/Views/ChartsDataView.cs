using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIDemo.ViewModels;

namespace Darkraise.Win32UIDemo.Views;

public class ChartsDataView : ViewBase<ChartsDataViewModel>
{
    protected override Control BuildView(ChartsDataViewModel vm)
    {
        return View.ScrollViewer(
            View.Stack(Orientation.Vertical, 24,
                View.Label("Charts & Data Display").FontSize(FontSize.Xl).Bold(),
                View.Label("Visualisations and data presentation — Chart (Line/Bar/Area), JsonTreeView, QrCode, SignaturePad.").Muted(),
                View.Divider(),

                View.Label("Chart — Line").FontSize(FontSize.Lg).Bold(),
                new Chart
                {
                    Kind = Chart.ChartKind.Line,
                    Series = [12, 18, 14, 22, 28, 24, 32, 38, 30, 42, 48, 44],
                    Width = 520, Height = 180,
                },

                View.Divider(),
                View.Label("Chart — Area").FontSize(FontSize.Lg).Bold(),
                new Chart
                {
                    Kind = Chart.ChartKind.Area,
                    Series = [12, 18, 14, 22, 28, 24, 32, 38, 30, 42, 48, 44],
                    Width = 520, Height = 180,
                },

                View.Divider(),
                View.Label("Chart — Bar").FontSize(FontSize.Lg).Bold(),
                new Chart
                {
                    Kind = Chart.ChartKind.Bar,
                    Series = [12, 18, 14, 22, 28, 24, 32, 38],
                    Width = 520, Height = 180,
                },

                View.Divider(),
                View.Label("JsonTreeView").FontSize(FontSize.Lg).Bold(),
                View.Label("Monospace dump (collapsible tree is a future enhancement).").Muted(),
                new JsonTreeView
                {
                    Json = "{\n  \"name\": \"Darkraise\",\n  \"version\": \"1.0.0\",\n  \"features\": [\"win32ui\", \"d2d\", \"axes\"]\n}",
                    Width = 480, Height = 140,
                },

                View.Divider(),
                View.Label("QrCode").FontSize(FontSize.Lg).Bold(),
                View.Label("Hash-pattern placeholder. Real Reed-Solomon encoding lands when a QR library is integrated.").Muted(),
                new QrCode { Text = "https://darkraise.dev", Width = 160, Height = 160 },

                View.Divider(),
                View.Label("SignaturePad").FontSize(FontSize.Lg).Bold(),
                View.Label("Click + drag to draw.").Muted(),
                new SignaturePad { Width = 480, Height = 160 },

                View.Spacer(16)
            ).Padding(24)
        );
    }
}
