namespace Darkraise.Win32UI.Tests;

using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Controls.Completion;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class CodeDisplayAsyncCompletionTests
{
    public CodeDisplayAsyncCompletionTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private sealed class SlowProvider : IAsyncCompletionProvider
    {
        public TaskCompletionSource<AsyncCompletionResult> Next = new();
        public int Calls;

        public Task<AsyncCompletionResult> GetCompletionsAsync(CompletionContext c, CancellationToken t)
        {
            Calls++;
            return Next.Task;
        }
    }

    private sealed class FixedProvider(params string[] labels) : ICompletionProvider
    {
        public IEnumerable<CompletionItem> GetCompletions(CompletionContext context) =>
            labels.Select(l => new CompletionItem { Label = l });
    }

    private static CodeDisplay Display(SlowProvider p, bool keepBuiltIns = false)
    {
        var d = new CodeDisplay { Language = CodeLanguage.CSharp, ReadOnly = false };
        if (!keepBuiltIns)
            d.ClearCompletionProviders();
        d.CompletionTriggerCharacters.Add('.');
        d.AddAsyncCompletionProvider(p);
        return d;
    }

    private static AsyncCompletionResult Items(bool incomplete, params string[] labels) =>
        new(labels.Select(l => new CompletionItem { Label = l }).ToList(), incomplete);

    [Fact]
    public void NeverCompletingProvider_DoesNotDelayTyping()
    {
        var p = new SlowProvider();
        var d = Display(p);
        var watch = Stopwatch.StartNew();
        foreach (var c in "vars.FileName = 1;")
            d.TypeForTest(c);
        Assert.True(watch.ElapsedMilliseconds < 500);
    }

    [Fact]
    public void ResultForSameWord_OpensFilteredByTypedPrefix()
    {
        var p = new SlowProvider();
        var d = Display(p);
        foreach (var c in "vars.")
            d.TypeForTest(c);
        d.TypeForTest('F');
        p.Next.SetResult(Items(false, "FileName", "FileBox", "Attempt"));
        d.PumpForTest();
        Assert.Equal(["FileBox", "FileName"], d.CompletionItems.Select(i => i.Label).Order());
    }

    [Fact]
    public void ResultForDifferentWord_IsNeverShown()
    {
        var p = new SlowProvider();
        var d = Display(p);
        foreach (var c in "vars.")
            d.TypeForTest(c);
        foreach (var c in "X;\n")
            d.TypeForTest(c);
        p.Next.SetResult(Items(false, "FileName"));
        d.PumpForTest();
        Assert.Empty(d.CompletionItems);
    }

    [Fact]
    public void CompleteResult_FiltersLocally_IncompleteRequestsAgain()
    {
        var p = new SlowProvider();
        var d = Display(p);
        foreach (var c in "vars.")
            d.TypeForTest(c);
        p.Next.SetResult(Items(false, "FileName", "FileBox"));
        d.PumpForTest();
        d.TypeForTest('F');
        Assert.Equal(1, p.Calls);
        p.Next = new();
        foreach (var c in ";\nvars.")
            d.TypeForTest(c);
        p.Next.SetResult(Items(true, "FileName"));
        d.PumpForTest();
        d.TypeForTest('F');
        Assert.Equal(3, p.Calls);
    }

    [Fact]
    public void SyncAndAsync_SyncFirst_AsyncMergedWithoutDuplicates()
    {
        var p = new SlowProvider();
        var d = Display(p);
        d.AddCompletionProvider(new FixedProvider("FileName", "Alpha"));
        foreach (var c in "vars.")
            d.TypeForTest(c);
        Assert.Equal(["Alpha", "FileName"], d.CompletionItems.Select(i => i.Label).Order());
        p.Next.SetResult(Items(false, "FileName", "FileBox"));
        d.PumpForTest();
        Assert.Equal(["Alpha", "FileBox", "FileName"], d.CompletionItems.Select(i => i.Label).Order());
    }

    [Fact]
    public void AFaultedOrCancelledResult_ShowsNothing()
    {
        var p = new SlowProvider();
        var d = Display(p);
        foreach (var c in "vars.")
            d.TypeForTest(c);
        p.Next.SetException(new System.InvalidOperationException("service down"));
        d.PumpForTest();
        Assert.Empty(d.CompletionItems);
    }

    [Fact]
    public void DocumentVersion_CountsEveryChange_AndTheProviderCountsSeeEveryProvider()
    {
        var d = Display(new SlowProvider(), keepBuiltIns: true);
        var before = d.DocumentVersion;
        foreach (var c in "ab")
            d.TypeForTest(c);
        Assert.Equal(before + 2, d.DocumentVersion);
        Assert.Equal(2, d.SyncProviderCountForTest);
        Assert.Equal(1, d.AsyncProviderCountForTest);
    }
}
