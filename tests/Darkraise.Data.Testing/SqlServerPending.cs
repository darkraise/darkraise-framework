namespace Darkraise.Data.Testing;

/// <summary>
/// The provider-neutral rows that do not pass on SQL Server yet, each skipped there only. The list is temporary: it shrinks
/// with the phases of docs/dforge/plans/2026-12-17-data-sqlserver-provider.md and goes with phase 7.
/// </summary>
internal static class SqlServerPending
{
    /// <summary>Set to 1, the pending rows run on SQL Server too, to find the ones that pass by now.</summary>
    public const string RunVariable = "DARKRAISE_DATA_PENDING";

    public static IReadOnlyList<string> Names => Pending;

    public static bool Runs(string name) =>
        Environment.GetEnvironmentVariable(RunVariable) == "1" || !Pending.Contains(name, StringComparer.Ordinal);

    private static string[] Pending =>
        [
            "Direct_forms",
            "Jobs_a_batch_that_fails_midway_returns_what_it_changed",
            "Jobs_a_concurrent_upsert_of_a_new_id_stores_one_row",
            "Jobs_a_job_that_left_the_predicate_keeps_its_row_and_history",
            "Jobs_an_update_that_stays_processing_keeps_the_later_heartbeat",
            "Jobs_an_upsert_gives_up_after_three_rounds",
            "Jobs_auto_create_makes_the_tables_on_the_first_operation",
            "Jobs_refuses_tables_without_the_claim_columns",
            "Jobs_registration_wires_retries_and_the_two_loggers",
            "Jobs_sixteen_fetchers_claim_each_job_once",
            "Jobs_without_auto_create_runs_no_ddl",
            "Query_subqueries_OneElement",
            "Save_graph_Severed",
            "Save_graph_Severed_round_trip",
            "Script_sums_and_holes_are_one_statement",
            "a11_single_in_a_subquery_fails_with_21000_on_a_second_row",
            "a3_no_hole_value_appears_in_the_command_text_of_any_raw_api",
        ];
}
