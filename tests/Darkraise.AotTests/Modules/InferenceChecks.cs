namespace Darkraise.AotTests.Modules;

// The kernels' checks are in SimdChecks.
internal static partial class InferenceChecks
{
    internal static void Register(List<Check> checks)
    {
        RegisterCompute(checks);
        RegisterFiles(checks);
        RegisterTokenization(checks);
        RegisterRunning(checks);
        RegisterVulkan(checks);
        RegisterTranslation(checks);
        RegisterTemplates(checks);
        RegisterConstraints(checks);
        RegisterModels(checks);
        RegisterEncoders(checks);
        RegisterEmbeddings(checks);
        RegisterNGrams(checks);
        RegisterProofreading(checks);
    }
}
