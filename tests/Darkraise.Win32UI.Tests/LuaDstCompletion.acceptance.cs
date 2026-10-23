namespace Darkraise.Win32UI.Tests;

using System;
using System.Collections.Generic;
using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Controls.Completion;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// Acceptance tests for the editor-level statements of the Lua and Don't Starve Together completion spec
/// (A2 comment toggles, A16 trigger rules). Expectations come from the spec text, not from the implementation.
/// </summary>
[Collection("ThemeManager")]
public class LuaDstCompletionAcceptance
{
    public LuaDstCompletionAcceptance() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private sealed class AlwaysOffers : ICompletionProvider
    {
        public IEnumerable<CompletionItem> GetCompletions(CompletionContext context)
        {
            yield return new CompletionItem { Label = "health", Kind = CompletionItemKind.Field };
        }
    }

    private static CodeDisplay Editor(CodeLanguage language, string code = "", bool luaTriggers = false)
    {
        var cd = new CodeDisplay
        {
            Code = code,
            Language = language,
            Width = 600,
            Height = 400,
            ReadOnly = false,
        };
        cd.ClearCompletionProviders();
        cd.AddCompletionProvider(new AlwaysOffers());
        if (luaTriggers)
        {
            cd.CompletionTriggerCharacters.Add('.');
            cd.CompletionTriggerCharacters.Add(':');
        }
        return cd;
    }

    // A2 ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void a2_toggle_line_comment_adds_dash_dash_space_then_removes_it()
    {
        var cd = Editor(CodeLanguage.Lua, "local x = 1");
        Assert.True(cd.SupportsLineComment);
        cd.ToggleLineComment();
        Assert.Equal("-- local x = 1", cd.Code);
        cd.ToggleLineComment();
        Assert.Equal("local x = 1", cd.Code);
    }

    [Fact]
    public void a2_toggle_line_comment_on_a_second_line_leaves_the_first_alone()
    {
        var cd = Editor(CodeLanguage.Lua, "a = 1\nb = 2");
        cd.GoToLine(2);
        cd.ToggleLineComment();
        Assert.Equal("a = 1\n-- b = 2", cd.Code);
        cd.ToggleLineComment();
        Assert.Equal("a = 1\nb = 2", cd.Code);
    }

    [Fact]
    public void a2_toggle_line_comment_on_a_selection_comments_every_line()
    {
        var cd = Editor(CodeLanguage.Lua, "a = 1\nb = 2\nc = 3");
        cd.SelectAll();
        cd.ToggleLineComment();
        Assert.Equal("-- a = 1\n-- b = 2\n-- c = 3", cd.Code);
        cd.ToggleLineComment();
        Assert.Equal("a = 1\nb = 2\nc = 3", cd.Code);
    }

    [Fact]
    public void a2_toggle_block_comment_wraps_the_selection_in_double_brackets()
    {
        var cd = Editor(CodeLanguage.Lua, "x = 1");
        cd.SelectAll();
        cd.ToggleBlockComment();
        Assert.StartsWith("--[[", cd.Code, StringComparison.Ordinal);
        Assert.EndsWith("]]", cd.Code, StringComparison.Ordinal);
        Assert.DoesNotContain("--[=[", cd.Code, StringComparison.Ordinal);
        Assert.Contains("x = 1", cd.Code, StringComparison.Ordinal);
    }

    [Fact]
    public void a2_toggle_block_comment_takes_level_one_when_the_selection_contains_a_closing_double_bracket()
    {
        var cd = Editor(CodeLanguage.Lua, "local s = [[abc]]");
        cd.SelectAll();
        cd.ToggleBlockComment();
        Assert.StartsWith("--[=[", cd.Code, StringComparison.Ordinal);
        Assert.EndsWith("]=]", cd.Code, StringComparison.Ordinal);
        Assert.Contains("local s = [[abc]]", cd.Code, StringComparison.Ordinal);
    }

    [Fact]
    public void a2_toggle_block_comment_over_several_lines_wraps_all_of_them()
    {
        var cd = Editor(CodeLanguage.Lua, "a = 1\nb = [[x]]\nc = 3");
        cd.SelectAll();
        cd.ToggleBlockComment();
        Assert.StartsWith("--[=[", cd.Code, StringComparison.Ordinal);
        Assert.EndsWith("]=]", cd.Code, StringComparison.Ordinal);
        Assert.Contains("a = 1\nb = [[x]]\nc = 3", cd.Code, StringComparison.Ordinal);
    }

    // A16 --------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("x = \"inst.")]
    [InlineData("x = 'inst:")]
    [InlineData("-- inst.")]
    [InlineData("-- inst:")]
    [InlineData("x = 1 -- inst.")]
    [InlineData("--[[\ninst.")]
    [InlineData("--[[\nfoo\ninst:")]
    [InlineData("local s = [[\ninst.")]
    [InlineData("local s = [==[\nline\ninst:")]
    public void a16_a_dot_or_colon_inside_a_string_or_comment_leaves_no_list(string typed)
    {
        var cd = Editor(CodeLanguage.Lua, luaTriggers: true);
        cd.TypeText(typed);
        Assert.False(cd.IsCompletionActive, "a list opened for: " + typed.Replace("\n", "\\n", StringComparison.Ordinal));
        Assert.Empty(cd.CompletionItems);
    }

    [Theory]
    [InlineData("local n = 1.")]
    [InlineData("local n = 12.")]
    [InlineData("local n = 1:")]
    [InlineData("1.")]
    [InlineData("x = 0x1F.")]
    public void a16_a_dot_or_colon_after_a_number_leaves_no_list(string typed)
    {
        var cd = Editor(CodeLanguage.Lua, luaTriggers: true);
        cd.TypeText(typed);
        Assert.False(cd.IsCompletionActive, "a list opened for: " + typed);
        Assert.Empty(cd.CompletionItems);
    }

    [Theory]
    [InlineData("local c = inst..")]
    [InlineData("local c = \"a\" ..")]
    [InlineData("print(inst..")]
    public void a16_the_second_dot_of_a_concatenation_leaves_no_list(string typed)
    {
        var cd = Editor(CodeLanguage.Lua, luaTriggers: true);
        cd.TypeText(typed);
        Assert.False(cd.IsCompletionActive, "a list stayed open for: " + typed);
        Assert.Empty(cd.CompletionItems);
    }

    [Theory]
    [InlineData("inst.")]
    [InlineData("inst.components.")]
    [InlineData("inst:")]
    [InlineData("f():")]
    [InlineData("t[1].")]
    public void a16_control_a_dot_or_colon_in_code_after_a_name_does_open_the_list(string typed)
    {
        var cd = Editor(CodeLanguage.Lua, luaTriggers: true);
        cd.TypeText(typed);
        Assert.True(cd.IsCompletionActive, "no list opened for: " + typed);
    }

    [Fact]
    public void a16_an_editor_with_no_trigger_characters_opens_nothing_on_a_dot()
    {
        var cd = Editor(CodeLanguage.Lua);
        Assert.Empty(cd.CompletionTriggerCharacters);
        cd.TypeText("inst.");
        Assert.False(cd.IsCompletionActive);
    }

    [Fact]
    public void a16_no_non_lua_language_opens_a_list_on_a_dot_or_colon()
    {
        var opened = new List<string>();
        foreach (var language in Enum.GetValues<CodeLanguage>().Where(l => l != CodeLanguage.Lua))
        {
            foreach (string typed in new[] { "inst.", "inst:", "a.b.", "Key=Value." })
            {
                var cd = Editor(language);
                cd.TypeText(typed);
                if (cd.IsCompletionActive)
                    opened.Add(language + ":" + typed);
            }
        }
        Assert.True(opened.Count == 0, "lists opened for: " + string.Join(", ", opened));
    }

    [Theory]
    [InlineData(CodeLanguage.SrScript)]
    [InlineData(CodeLanguage.Json)]
    [InlineData(CodeLanguage.SrConfig)]
    public void a16_the_sr_script_json_and_sr_config_editors_have_no_trigger_characters(CodeLanguage language)
    {
        var cd = new CodeDisplay
        {
            Language = language,
            Width = 600,
            Height = 400,
            ReadOnly = false,
        };
        Assert.Empty(cd.CompletionTriggerCharacters);
        cd.TypeText("value.");
        Assert.False(cd.IsCompletionActive);
    }
}
