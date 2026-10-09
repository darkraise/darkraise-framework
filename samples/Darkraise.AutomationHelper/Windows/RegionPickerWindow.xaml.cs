using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.AutomationHelper.Windows;

public partial class RegionPickerWindow : Window
{
    const int MagnifierSampleSize = 16;

    Point _startPoint;
    bool _isDragging;
    readonly ImageData? _screenSnapshot;
    readonly byte[] _magnifierPixels = new byte[MagnifierSampleSize * MagnifierSampleSize * 4];
    readonly WriteableBitmap _magnifierBitmap = new(MagnifierSampleSize, MagnifierSampleSize, 96, 96, PixelFormats.Bgra32, null);
    double _dpiScaleX = 1.0;
    double _dpiScaleY = 1.0;

    public AutoRect SelectedRegion { get; private set; }
    public bool WasCancelled { get; private set; } = true;

    public RegionPickerWindow(ImageData? screenSnapshot = null)
    {
        InitializeComponent();
        _screenSnapshot = screenSnapshot;
        MagnifierImage.Source = _magnifierBitmap;

        Loaded += OnLoaded;
        KeyDown += OnKeyDown;
        MouseDown += OnMouseDown;
        MouseMove += OnMouseMove;
        MouseUp += OnMouseUp;
    }

    void OnLoaded(object sender, RoutedEventArgs e)
    {
        var source = PresentationSource.FromVisual(this);
        if (source?.CompositionTarget is not null)
        {
            _dpiScaleX = source.CompositionTarget.TransformToDevice.M11;
            _dpiScaleY = source.CompositionTarget.TransformToDevice.M22;
        }
    }

    void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            WasCancelled = true;
            Close();
        }
    }

    void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Left)
            return;

        _isDragging = true;
        _startPoint = e.GetPosition(SelectionCanvas);
        SelectionRect.Visibility = Visibility.Visible;

        Canvas.SetLeft(SelectionRect, _startPoint.X);
        Canvas.SetTop(SelectionRect, _startPoint.Y);
        SelectionRect.Width = 0;
        SelectionRect.Height = 0;

        CaptureMouse();
    }

    void OnMouseMove(object sender, MouseEventArgs e)
    {
        var currentPoint = e.GetPosition(SelectionCanvas);
        UpdateMagnifier(currentPoint);

        if (!_isDragging)
            return;

        var x = Math.Min(_startPoint.X, currentPoint.X);
        var y = Math.Min(_startPoint.Y, currentPoint.Y);
        var width = Math.Abs(currentPoint.X - _startPoint.X);
        var height = Math.Abs(currentPoint.Y - _startPoint.Y);

        Canvas.SetLeft(SelectionRect, x);
        Canvas.SetTop(SelectionRect, y);
        SelectionRect.Width = width;
        SelectionRect.Height = height;

        // Show size tooltip
        SizeTooltip.Visibility = Visibility.Visible;
        SizeText.Text = $"{(int)width} x {(int)height}";
        PositionNearCursor(SizeTooltip, currentPoint, 12, 12);
    }

    void OnMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDragging || e.ChangedButton != MouseButton.Left)
            return;

        _isDragging = false;
        ReleaseMouseCapture();

        var currentPoint = e.GetPosition(SelectionCanvas);

        var x = (int)Math.Min(_startPoint.X, currentPoint.X);
        var y = (int)Math.Min(_startPoint.Y, currentPoint.Y);
        var width = (int)Math.Abs(currentPoint.X - _startPoint.X);
        var height = (int)Math.Abs(currentPoint.Y - _startPoint.Y);

        if (width > 5 && height > 5)
        {
            var left = DipToPxX(x);
            var top = DipToPxY(y);
            var pxWidth = Math.Max(1, DipToPxWidth(width));
            var pxHeight = Math.Max(1, DipToPxHeight(height));
            SelectedRegion = AutoRect.FromXYWH(left, top, pxWidth, pxHeight);
            WasCancelled = false;
        }

        Close();
    }

    void UpdateMagnifier(Point cursorPoint)
    {
        if (_screenSnapshot is null || _screenSnapshot.Width <= 0 || _screenSnapshot.Height <= 0)
            return;

        var px = Math.Clamp(DipToPxX(cursorPoint.X), 0, _screenSnapshot.Width - 1);
        var py = Math.Clamp(DipToPxY(cursorPoint.Y), 0, _screenSnapshot.Height - 1);

        FillMagnifierPixels(px, py);
        _magnifierBitmap.WritePixels(
            new Int32Rect(0, 0, MagnifierSampleSize, MagnifierSampleSize),
            _magnifierPixels,
            MagnifierSampleSize * 4,
            0
        );

        var argb = _screenSnapshot.Pixels[(py * _screenSnapshot.Width) + px];
        var r = (byte)((argb >> 16) & 0xFF);
        var g = (byte)((argb >> 8) & 0xFF);
        var b = (byte)(argb & 0xFF);

        MagnifierInfoText.Text = $"({px}, {py})  #{r:X2}{g:X2}{b:X2}";
        MagnifierBorder.Visibility = Visibility.Visible;
        PositionNearCursor(MagnifierBorder, cursorPoint, 24, 38);
    }

    void FillMagnifierPixels(int centerX, int centerY)
    {
        if (_screenSnapshot is null)
            return;

        var half = MagnifierSampleSize / 2;
        for (int y = 0; y < MagnifierSampleSize; y++)
        {
            var srcY = Math.Clamp(centerY - half + y, 0, _screenSnapshot.Height - 1);
            for (int x = 0; x < MagnifierSampleSize; x++)
            {
                var srcX = Math.Clamp(centerX - half + x, 0, _screenSnapshot.Width - 1);
                var argb = _screenSnapshot.Pixels[(srcY * _screenSnapshot.Width) + srcX];

                var bi = (y * MagnifierSampleSize + x) * 4;
                _magnifierPixels[bi] = (byte)(argb & 0xFF);
                _magnifierPixels[bi + 1] = (byte)((argb >> 8) & 0xFF);
                _magnifierPixels[bi + 2] = (byte)((argb >> 16) & 0xFF);
                _magnifierPixels[bi + 3] = 0xFF;
            }
        }
    }

    void PositionNearCursor(FrameworkElement element, Point cursorPoint, double offsetX, double offsetY)
    {
        element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var desiredWidth = element.DesiredSize.Width;
        var desiredHeight = element.DesiredSize.Height;

        var x = cursorPoint.X + offsetX;
        var y = cursorPoint.Y + offsetY;

        var maxX = Math.Max(8, SelectionCanvas.ActualWidth - desiredWidth - 8);
        var maxY = Math.Max(8, SelectionCanvas.ActualHeight - desiredHeight - 8);

        if (x > maxX)
            x = Math.Max(8, cursorPoint.X - desiredWidth - offsetX);

        if (y > maxY)
            y = Math.Max(8, cursorPoint.Y - desiredHeight - offsetY);

        Canvas.SetLeft(element, x);
        Canvas.SetTop(element, y);
    }

    int DipToPxX(double value) => (int)Math.Round(value * _dpiScaleX);

    int DipToPxY(double value) => (int)Math.Round(value * _dpiScaleY);

    int DipToPxWidth(int value) => (int)Math.Round(value * _dpiScaleX);

    int DipToPxHeight(int value) => (int)Math.Round(value * _dpiScaleY);
}
