namespace Darkraise.Tests.Scripting.Language;

// Classes, accessors, destructuring, spread and the iteration protocol.
[Trait("Category", "Webview")]
public sealed class LanguageScriptTests
{
    public static TheoryData<string> Scripts => DifferentialScript.Named("lang-*.js");

    [Theory]
    [MemberData(nameof(Scripts))]
    public void Prints_what_node_prints(string name) => DifferentialScript.PrintsWhatNodePrints(name);
}
