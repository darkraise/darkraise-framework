namespace Darkraise.Win32UI.Tests;

using System.Collections.Generic;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Controls.Editing;
using Darkraise.Win32UI.Controls.Refactoring;
using Darkraise.Win32UI.Theming;

/// <summary>Rename symbol (F2): the inline box, the whole-word fallback, provider override, and undo grouping.</summary>
[Collection("ThemeManager")]
public class CodeDisplayRenameTests
{
    private const int F2 = 0x71,
        Enter = 0x0D,
        Esc = 0x1B,
        Backspace = 0x08,
        VkZ = 0x5A;

    public CodeDisplayRenameTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor(string code = "") =>
        new()
        {
            Code = code,
            Language = CodeLanguage.CSharp,
            Width = 600,
            Height = 400,
            ReadOnly = false,
        };

    private static void Type(CodeDisplay cd, string s)
    {
        foreach (char c in s)
            cd.OnChar(c);
    }

    [Fact]
    public void F2_OpensBoxWithIdentifier()
    {
        var cd = Editor("foo = 1"); // caret at (0,0) over "foo"
        cd.HandleKey(F2, false, false);
        Assert.True(cd.DebugRenameActive);
        Assert.Equal("foo", cd.DebugRenameText);
    }

    [Fact]
    public void F2_NoOpOffIdentifier()
    {
        var cd = Editor("   x");
        cd.HandleKey(F2, false, false); // caret at column 0 (whitespace)
        Assert.False(cd.DebugRenameActive);
    }

    [Fact]
    public void Commit_RenamesAllWholeWordOccurrences()
    {
        var cd = Editor("foo = foo + 1\nbar = foo");
        cd.HandleKey(F2, false, false);
        cd.HandleKey(Backspace, false, false);
        cd.HandleKey(Backspace, false, false);
        cd.HandleKey(Backspace, false, false); // clear "foo"
        Type(cd, "baz");
        cd.HandleKey(Enter, false, false);
        Assert.Equal("baz = baz + 1\nbar = baz", cd.Code);
        Assert.False(cd.DebugRenameActive);
    }

    [Fact]
    public void Commit_DoesNotTouchSubstrings()
    {
        var cd = Editor("id idx id");
        cd.HandleKey(F2, false, false); // rename "id"
        cd.HandleKey(Backspace, false, false);
        cd.HandleKey(Backspace, false, false);
        Type(cd, "key");
        cd.HandleKey(Enter, false, false);
        Assert.Equal("key idx key", cd.Code); // "idx" is left alone
    }

    [Fact]
    public void Escape_CancelsWithoutChange()
    {
        var cd = Editor("foo = foo");
        cd.HandleKey(F2, false, false);
        Type(cd, "x");
        cd.HandleKey(Esc, false, false);
        Assert.False(cd.DebugRenameActive);
        Assert.Equal("foo = foo", cd.Code);
    }

    [Fact]
    public void Rename_IsOneUndoUnit()
    {
        var cd = Editor("a + a + a");
        cd.RenameSymbol("b");
        Assert.Equal("b + b + b", cd.Code);
        cd.HandleKey(VkZ, ctrl: true, shift: false);
        Assert.Equal("a + a + a", cd.Code);
    }

    [Fact]
    public void Provider_OverridesFallback()
    {
        var cd = Editor("foo = foo");
        cd.AddRenameProvider(new FirstOnlyProvider());
        cd.RenameSymbol("baz");
        Assert.Equal("baz = foo", cd.Code); // provider returned only the first occurrence
    }

    // A provider that renames only the first occurrence (proving providers win over the whole-word fallback).
    private sealed class FirstOnlyProvider : IRenameProvider
    {
        public IReadOnlyList<CodeTextEdit>? GetRenameEdits(RenameContext context, string newName) =>
            [
                new CodeTextEdit
                {
                    StartLine = context.Line,
                    StartColumn = context.Column,
                    EndLine = context.Line,
                    EndColumn = context.Column + context.Identifier.Length,
                    NewText = newName,
                },
            ];
    }
}
