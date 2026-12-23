using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

// What the mouse and Ctrl+A select in a text field, without its native EDIT, whose place under the pointer the test names.
[Collection("LiveInputState")]
public sealed class TextBoxPressTests
{
    private const string Lines = "aa bb\ncc dd\nee ff";

    public TextBoxPressTests() => ThemeManager.Initialize();

    // The EDIT counts a line break of the text as two characters.
    private sealed class Area : Textarea
    {
        // Not measured, which DirectWrite does.
        internal Area() => LineHeightOverrideForTest = 20;

        internal int At { get; set; }

        protected override int CharIndexFromPoint(int x, int y) => At;
    }

    private sealed class Line : TextBox
    {
        internal int At { get; set; }

        protected override int CharIndexFromPoint(int x, int y) => At;
    }

    private static void Press(TextBox field, int presses = 1, int x = 5)
    {
        for (int i = 0; i < presses; i++)
        {
            field.OnMouseDown(MouseButton.Left, x, 5);
            field.OnMouseUp(MouseButton.Left, x, 5);
        }
    }

    [Theory]
    [InlineData(17, 1, 15, 15)]
    [InlineData(17, 2, 15, 17)]
    [InlineData(8, 2, 6, 8)]
    [InlineData(17, 3, 12, 17)]
    [InlineData(8, 3, 6, 12)]
    [InlineData(0, 3, 0, 6)]
    public void ATextArea_SelectsTheWordAndTheLineUnderThePointer(int at, int presses, int start, int end)
    {
        var area = new Area { Text = Lines, At = at };
        Press(area, presses);
        Assert.Equal((start, end), area.SelectedRange);
    }

    [Fact]
    public void APressWithShift_SelectsFromWhereTheSelectionBegan()
    {
        var area = new Area { Text = Lines, At = 8 };
        Press(area);
        InputState.KeyDownOverrideForTest = vk => vk == 0x10;
        try
        {
            area.At = 17;
            Press(area, x: 50);
            Assert.Equal((7, 15), area.SelectedRange);
            area.At = 0;
            Press(area, x: 90);
            Assert.Equal((0, 7), area.SelectedRange);
        }
        finally
        {
            InputState.KeyDownOverrideForTest = _ => false;
        }
    }

    // Not where the pointer last pressed: a script or a key may have selected since.
    [Fact]
    public void APressWithShift_ExtendsASelectionThePointerDidNotMake()
    {
        var area = new Area { Text = Lines, At = 17 };
        Press(area);
        area.Select(0, 15);
        InputState.KeyDownOverrideForTest = vk => vk == 0x10;
        try
        {
            area.At = 8;
            Press(area, x: 50);
            Assert.Equal((0, 7), area.SelectedRange);
        }
        finally
        {
            InputState.KeyDownOverrideForTest = _ => false;
        }
    }

    // The EDIT tells of a selection in order, whichever of its ends the pointer moves.
    [Fact]
    public void ADragToTheLeft_BringsTheStartOfALongLineIntoView()
    {
        var line = new Line { Text = new string('a', 50), At = 50 };
        line.OnGotFocus();
        line.OnMouseDown(MouseButton.Left, 90, 5);
        line.SelectionOverrideForTest = (50, 50);
        Assert.True(PaintedAt(line) < 0);

        line.At = 0;
        line.OnMouseMove(5, 5);
        line.SelectionOverrideForTest = (0, 50);

        Assert.Equal((float)TextBox.InnerTextPadding, PaintedAt(line));
    }

    private static float PaintedAt(TextBox field)
    {
        var context = new RecordingDrawingContext();
        field.OnPaintContent(context, new Rectangle(0, 0, 100, 30));
        return Assert.Single(context.Texts).X;
    }

    [Fact]
    public void ADrag_SelectsUntilTheButtonIsUp()
    {
        var area = new Area { Text = Lines, At = 8 };
        area.OnMouseDown(MouseButton.Left, 5, 5);
        area.At = 3;
        area.OnMouseMove(9, 5);
        Assert.Equal((3, 7), area.SelectedRange);
        area.OnMouseUp(MouseButton.Left, 9, 5);
        area.At = 17;
        area.OnMouseMove(20, 5);
        Assert.Equal((3, 7), area.SelectedRange);
    }

    [Fact]
    public void AMoveAfterALostCapture_SelectsNothingMore()
    {
        var area = new Area { Text = Lines, At = 8 };
        area.OnMouseDown(MouseButton.Left, 5, 5);
        area.OnMouseCaptureLost();
        area.At = 17;
        area.OnMouseMove(20, 5);
        Assert.Equal((7, 7), area.SelectedRange);
    }

    // The first press of a double click made the host open the field, and placed the caret in it.
    [Fact]
    public void APressTakenOver_SelectsFromTheCaret_AndIsTheFirstOfADoubleClick()
    {
        var area = new Area { Text = Lines };
        area.Select(7, 0);
        area.TakePress(5, 5);
        area.At = 17;
        area.OnMouseMove(20, 5);
        Assert.Equal((7, 15), area.SelectedRange);
        area.OnMouseUp(MouseButton.Left, 20, 5);

        area.At = 8;
        Press(area);
        Assert.Equal((6, 8), area.SelectedRange);
    }

    // As where a focus listener of the page selected it.
    [Fact]
    public void APressTakenOverWithTextSelected_LeavesTheSelection()
    {
        var area = new Area { Text = Lines, At = 17 };
        area.Select(3, 9);
        area.TakePress(5, 5);
        area.OnMouseMove(20, 5);
        Assert.Equal((3, 12), area.SelectedRange);
    }

    // A popover brings its field the pointer itself; a host that follows the pointer needs it from outside the field too.
    [Fact]
    public void OnlyAFieldWithAPointerHost_CapturesTheMouse()
    {
        var plain = new Area { Text = Lines };
        plain.OnMouseDown(MouseButton.Left, 5, 5);
        Assert.False(plain.HasMouseCapture);

        var seen = new List<HostPointerKind>();
        TextBox hosted = Hosted(new Area { Text = Lines }, seen);
        hosted.OnMouseDown(MouseButton.Left, 5, 5);
        Assert.True(hosted.HasMouseCapture);
        hosted.OnMouseUp(MouseButton.Left, 5, 5);
        Assert.False(hosted.HasMouseCapture);
        hosted.OnMouseCaptureLost();
        Assert.Equal([HostPointerKind.Down, HostPointerKind.Up, HostPointerKind.Cancel], seen);
    }

    private static TextBox Hosted(TextBox field, List<HostPointerKind> seen)
    {
        field.HostPointer = input =>
        {
            seen.Add(input.Kind);
            return true;
        };
        return field;
    }

    // The menu takes the mouse, and gets the release of the button that was down. Without an EDIT there is none to show.
    [Fact]
    public void ThePressThatOpensTheMenu_EndsTheOneBeforeIt()
    {
        var seen = new List<HostPointerKind>();
        TextBox box = Hosted(new Line { Text = "abc", At = 3 }, seen);
        box.OnMouseDown(MouseButton.Left, 5, 5);
        box.OnMouseDown(MouseButton.Right, 5, 5);

        Assert.False(box.HasMouseCapture);
        Assert.Equal([HostPointerKind.Down, HostPointerKind.Down, HostPointerKind.Cancel], seen);

        ((Line)box).At = 0;
        box.OnMouseMove(1, 5);
        Assert.Equal((3, 3), box.SelectedRange);
    }

    [Fact]
    public void CtrlA_SelectsAllOfAField_UnlessItsHostKeepsTheKey()
    {
        var area = new Area { Text = Lines };
        area.SelectAllByKey('A');
        Assert.Equal((0, Lines.Length), area.SelectedRange);

        area.Select(2, 0);
        area.HostKeyDown = _ => true;
        area.SelectAllByKey('A');
        Assert.Equal((2, 2), area.SelectedRange);
    }

    private sealed class CountingArea : Textarea
    {
        internal int Changes { get; private set; }

        private protected override void OnEditChanged() => Changes++;

        internal void TellOfChange() => HandleMessage(NativeConstants.WM_COMMAND, NativeConstants.EN_CHANGE << 16, IntPtr.Zero);
    }

    // Where typing takes a selection's place the EDIT tells of the removal and of the letter, in one key's message.
    [Fact]
    public void WhatTheEditTellsOfWithinOneMessage_IsOneChange()
    {
        var area = new CountingArea();
        area.EnterEdit();
        area.TellOfChange();
        area.EnterEdit();
        area.TellOfChange();
        area.LeaveEdit();
        Assert.Equal(0, area.Changes);
        area.LeaveEdit();
        Assert.Equal(1, area.Changes);

        area.EnterEdit();
        area.LeaveEdit();
        Assert.Equal(1, area.Changes);
        area.TellOfChange();
        Assert.Equal(2, area.Changes);
    }

    [Theory]
    [InlineData(new[] { 0.25f, 0.25f, 0.25f, 0.25f }, new[] { 0, 0, 0, 1 })]
    [InlineData(new[] { 0.5f, -0.25f, -0.75f }, new[] { 0, 0, -1 })]
    [InlineData(new[] { 3.5f, 0.5f }, new[] { 3, 1 })]
    public void PartsOfALine_AddUpToWholeOnes(float[] wheel, int[] expected)
    {
        float part = 0;
        var whole = new List<int>();
        foreach (float lines in wheel)
        {
            (int moved, part) = Textarea.WholeLines(part, lines);
            whole.Add(moved);
        }
        Assert.Equal(expected, whole);
    }

    // Characters 20 wide with a space of 10 after each. Chrome 150 goes behind one from the middle of both on: at 15, 45 and
    // so on. A letter with its accent is one character, and so is a couple of joined emoji.
    private static float Spaced(string part) => 30 * SpacedLine.CharactersIn(part);

    private const string Joined = "a\u0301bc\U0001F468\u200D\U0001F469d";

    [Theory]
    [InlineData("abcdef", -5f, 0)]
    [InlineData("abcdef", 14f, 0)]
    [InlineData("abcdef", 16f, 1)]
    [InlineData("abcdef", 164f, 5)]
    [InlineData("abcdef", 166f, 6)]
    [InlineData(Joined, 16f, 2)]
    [InlineData(Joined, 104f, 4)]
    [InlineData(Joined, 106f, 9)]
    [InlineData(Joined, 136f, 10)]
    public void APressInSpacedText_IsBetweenTwoCharacters(string text, float x, int index) =>
        Assert.Equal(index, new SpacedLine(text, Spaced).IndexAt(x));

    // The place of each is measured from one that shows, so a long line costs no more than its visible part.
    [Fact]
    public void SpacedText_IsDrawnWhereItShows()
    {
        int measured = 0;
        var line = new SpacedLine(
            new string('a', 100_000),
            part =>
            {
                measured++;
                return Spaced(part);
            }
        );

        Assert.Equal([("a", 29_970f), ("a", 30_000f), ("a", 30_030f)], line.Between(29_985, 30_060, 1001));
        Assert.InRange(measured, 1, 10);
        // Characters a spacing below zero leaves no width.
        Assert.Equal(51, new SpacedLine(new string('a', 1000), _ => 0).Between(0, 50, 0).Count);
    }
}
