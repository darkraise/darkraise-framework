namespace Darkraise.Tests.Scripting.Vm;

// The language core: operators, control flow, functions, exceptions, objects.
[Trait("Category", "Webview")]
public sealed class VmScriptTests
{
    public static TheoryData<string> Scripts => DifferentialScript.Named("vm-*.js");

    [Theory]
    [MemberData(nameof(Scripts))]
    public void Prints_what_node_prints(string name) => DifferentialScript.PrintsWhatNodePrints(name);
}
