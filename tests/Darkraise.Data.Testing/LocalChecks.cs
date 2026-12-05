using Darkraise.Data.Testing.Model;
#if DATA_DRIVER_POSTGRES
using Darkraise.Data.Testing.Query;
#endif

namespace Darkraise.Data.Testing;

/// <summary>
/// The server-less checks: they run in both hosts as rows of server <c>local</c>, whether or not a database server is
/// announced. A check that builds a model is listed only under <c>DATA_DRIVER_POSTGRES</c>.
/// </summary>
public static class LocalChecks
{
    public static IReadOnlyList<BehaviourTest> All { get; } =
    [
        BehaviourSuite.Test(BinderChecks.Every_form_round_trips),
        BehaviourSuite.Test(BinderChecks.Narrowing_enum_reads_throw_without_the_value),
        BehaviourSuite.Test(BinderChecks.Enum_text_is_exact),
        BehaviourSuite.Test(ScannerChecks.Member_reads_match_the_jit),
#if DATA_DRIVER_POSTGRES
        BehaviourSuite.Test(ModelChecks.Every_kind_model),
        BehaviourSuite.Test(ModelChecks.Startup_failures_under_aot),
        BehaviourSuite.Test(ModelChecks.Anonymous_key),
        BehaviourSuite.Test(ReadmeModel.Model_sample),
        BehaviourSuite.Test(QueryProbes.Contains_trees_evaluate),
        BehaviourSuite.Test(QueryProbes.Enum_reads_and_entity_materializer_by_visitor),
#endif
        BehaviourSuite.Test(ModelChecks.Scalar_values),
    ];
}
