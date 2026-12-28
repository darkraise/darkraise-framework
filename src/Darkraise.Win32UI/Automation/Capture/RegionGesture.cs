using System.Globalization;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;

namespace Darkraise.Win32UI.Automation.Capture;

/// <summary>
/// Press, drag and release select; a click without movement inside the selection keeps it; arrow keys nudge it and
/// Shift+arrow keys resize it by one pixel; Enter, or a double-click inside it, confirms on the release.
/// </summary>
internal sealed class RegionGesture : CaptureGesture<PickedRegion>
{
    readonly LiveMatchRunner? _match;
    AutoPoint? _cursor;
    AutoPoint? _pressed;
    bool _moved;
    bool _confirmOnRelease;
    AutoRect? _selection;
    AutoRect? _shown;
    string? _matchLine;

    public RegionGesture(CaptureContext context, RegionPickerOptions? options, TimeSpan? matchDelay = null)
        : base(context)
    {
        if (options?.MatchMinScore is { } minScore)
        {
            _match = new LiveMatchRunner(
                (selection, token) =>
                    LiveMatch.Run(context.Snapshot, CaptureGeometry.ToClient(selection, context.Screen), minScore, token),
                (selection, line) => context.Post(() => Matched(selection, line)),
                matchDelay ?? LiveMatch.Delay
            );
        }
    }

    public override CaptureScene Scene
    {
        get
        {
            List<string> card = [];
            if (_shown is { } shown)
            {
                card.Add(CaptureGeometry.RectText(shown));
                if (_matchLine is not null)
                    card.Add(_matchLine);
            }
            else if (_cursor is { } cursor)
            {
                card.Add(string.Create(CultureInfo.InvariantCulture, $"({cursor.X}, {cursor.Y})"));
            }
            return new CaptureScene(null, _shown, Context.WithKeyboardLine(card), true);
        }
    }

    public override void Move(AutoPoint point)
    {
        _cursor = point;
        if (_pressed is not { } pressed)
            return;
        if (point != pressed)
            _moved = true;
        if (_moved)
            Show(CaptureGeometry.Selection(pressed, point));
    }

    public override void LeftDown(AutoPoint point) => Press(point, confirmOnRelease: false);

    public override void DoubleClick(AutoPoint point) =>
        Press(point, confirmOnRelease: _selection is { } selection && selection.Contains(point));

    public override void LeftUp(AutoPoint point)
    {
        if (_pressed is not { } pressed)
            return;
        _cursor = point;
        _pressed = null;
        if (!_moved && _confirmOnRelease)
        {
            Confirm();
            return;
        }
        if (!_moved && point == pressed && _selection is { } kept && kept.Contains(point))
            return;
        _selection = CaptureGeometry.Selection(pressed, point);
        Show(_selection);
    }

    public override void Key(int virtualKey, bool shift)
    {
        if (_pressed is not null)
            return;
        if (virtualKey == CaptureNative.VK_RETURN)
        {
            Confirm();
            return;
        }
        if (_selection is not { } selection)
            return;
        var (dx, dy) = virtualKey switch
        {
            CaptureNative.VK_LEFT => (-1, 0),
            CaptureNative.VK_RIGHT => (1, 0),
            CaptureNative.VK_UP => (0, -1),
            CaptureNative.VK_DOWN => (0, 1),
            _ => (0, 0),
        };
        if (dx == 0 && dy == 0)
            return;
        _selection = shift
            ? CaptureGeometry.Resize(selection, dx, dy, Context.Screen)
            : CaptureGeometry.Nudge(selection, dx, dy, Context.Screen);
        Show(_selection);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _match?.Dispose();
        base.Dispose(disposing);
    }

    void Press(AutoPoint point, bool confirmOnRelease)
    {
        _cursor = point;
        _pressed = point;
        _moved = false;
        _confirmOnRelease = confirmOnRelease;
    }

    void Confirm()
    {
        if (_selection is not { } selection)
            return;
        var pixels = CaptureGeometry.ToClient(selection, Context.Screen);
        Complete(
            new PickedRegion(
                selection,
                Context.Snapshot.SubImage(pixels.Left, pixels.Top, pixels.Width, pixels.Height),
                new WindowHandle(Context.WindowBelow(selection.Center)?.Handle ?? 0)
            )
        );
    }

    void Show(AutoRect? selection)
    {
        if (selection == _shown)
            return;
        _shown = selection;
        _matchLine = null;
        if (_match is null)
            return;
        if (selection is { } shown && LiveMatch.Matchable(shown))
            _match.Request(shown);
        else
            _match.Cancel();
    }

    void Matched(AutoRect selection, string line)
    {
        if (_shown == selection)
            _matchLine = line;
    }
}
