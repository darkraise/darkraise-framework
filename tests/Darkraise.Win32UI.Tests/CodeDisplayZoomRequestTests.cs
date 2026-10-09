namespace Darkraise.Win32UI.Tests;

using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// A host that keeps one font size for every editor subscribes to the request and owns the step; an
/// editor nobody listens to keeps zooming itself, which is what every existing caller relies on.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplayZoomRequestTests
{
    public CodeDisplayZoomRequestTests() => ThemeManager.Initialize();

    private static (CodeDisplay Editor, List<CodeZoomRequest> Requests) Subscribed()
    {
        var editor = new CodeDisplay
        {
            Code = "alpha",
            Width = 600,
            Height = 400,
        };
        var requests = new List<CodeZoomRequest>();
        editor.ZoomRequested += requests.Add;
        return (editor, requests);
    }

    [Fact]
    public void ZoomIn_WithASubscriber_RaisesInAndLeavesTheSizeAlone()
    {
        var (editor, requests) = Subscribed();
        float before = editor.FontSize;

        editor.ZoomIn();

        Assert.Equal(new[] { CodeZoomRequest.In }, requests);
        Assert.Equal(before, editor.FontSize);
    }

    [Fact]
    public void ZoomOut_WithASubscriber_RaisesOut()
    {
        var (editor, requests) = Subscribed();
        float before = editor.FontSize;

        editor.ZoomOut();

        Assert.Equal(new[] { CodeZoomRequest.Out }, requests);
        Assert.Equal(before, editor.FontSize);
    }

    [Fact]
    public void ResetZoom_WithASubscriber_RaisesReset()
    {
        var (editor, requests) = Subscribed();
        editor.FontSize = 20f;

        editor.ResetZoom();

        Assert.Equal(new[] { CodeZoomRequest.Reset }, requests);
        Assert.Equal(20f, editor.FontSize);
    }

    [Fact]
    public void TheKeymapCommands_RaiseTheSameRequests()
    {
        var (editor, requests) = Subscribed();

        Assert.True(editor.ExecuteCommand(CodeEditorCommand.ZoomIn));
        Assert.True(editor.ExecuteCommand(CodeEditorCommand.ZoomOut));
        Assert.True(editor.ExecuteCommand(CodeEditorCommand.ResetZoom));

        Assert.Equal(new[] { CodeZoomRequest.In, CodeZoomRequest.Out, CodeZoomRequest.Reset }, requests);
    }

    [Fact]
    public void WithoutASubscriber_TheEditorZoomsItself()
    {
        var editor = new CodeDisplay { Code = "alpha" };
        float before = editor.FontSize;

        editor.ZoomIn();
        Assert.Equal(before + 1f, editor.FontSize);

        editor.ZoomOut();
        editor.ZoomOut();
        Assert.Equal(before - 1f, editor.FontSize);

        editor.ResetZoom();
        Assert.Equal(before, editor.FontSize);
    }

    [Fact]
    public void RemovingTheLastSubscriber_RestoresSelfZoom()
    {
        var editor = new CodeDisplay { Code = "alpha" };
        void Ignore(CodeZoomRequest _) { }
        editor.ZoomRequested += Ignore;
        editor.ZoomRequested -= Ignore;
        float before = editor.FontSize;

        editor.ZoomIn();

        Assert.Equal(before + 1f, editor.FontSize);
    }
}
