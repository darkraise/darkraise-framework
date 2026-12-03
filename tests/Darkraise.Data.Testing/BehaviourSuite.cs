using Darkraise.Data.Testing.Behaviour;
#if DATA_DRIVER_POSTGRES
using Darkraise.Data.Testing.Behaviour.Postgres;
#endif

namespace Darkraise.Data.Testing;

/// <summary>Every behaviour test, listed by hand so that a host needs no reflection to find them.</summary>
public static class BehaviourSuite
{
    public static IReadOnlyList<BehaviourTest> All { get; } =
    [
        Test(OpeningExchange.Server_answers_its_opening_exchange),
#if DATA_DRIVER_POSTGRES
        Test(Connecting.Opens_from_options_string_and_uri, "postgres"),
        Test(Executing.Select_one_and_parameters, "postgres"),
        Test(Tls.Prefer_validates_when_tls_is_used, "postgres"),
        Test(Tls.Default_mode_rejects_an_untrusted_certificate, "postgres"),
        Test(Tls.Verification_modes, "postgres"),
        Test(Tls.Password_methods, "postgres"),
        Test(Values.Every_kind_and_null_round_trip, "postgres"),
        Test(Values.Timestamps_ignore_the_session_time_zone, "postgres"),
        Test(Arrays.Every_kind_through_unnest_and_any, "postgres"),
        Test(Errors.Unique_violation_and_cast_failure, "postgres"),
        Test(Batches.One_round_trip_and_statement_index, "postgres"),
        Test(Batches.Copy_is_refused, "postgres"),
        Test(Preparing.Deallocate_and_alter_table, "postgres"),
        Test(Transactions.Levels_rollback_and_dispose, "postgres"),
        Test(Transactions.Begin_commits_only_on_commit, "postgres"),
        Test(Transactions.A_refused_begin_runs_no_statement, "postgres"),
        Test(Cancelling.Sleep_timeout_and_token, "postgres"),
        Test(Pooling.Idle_rule_cases, "postgres"),
        Test(Pooling.Concurrent_stress, "postgres"),
        Test(Pooling.Reset_and_advisory_lock, "postgres"),
        Test(Readme.Sample, "postgres"),
        // Qualified: Darkraise.Data.Testing.Model, the namespace, would hide the class.
        Test(Behaviour.Postgres.Model.Entities_round_trip_through_the_binders, "postgres"),
        Test(Behaviour.Postgres.Model.Narrowing_enums_out_of_range_throw, "postgres"),
        Test(CastRule.Every_kind_round_trips_under_its_store_types, "postgres"),
        Test(Saving.Insert_reads_back_keys_and_defaults, "postgres"),
        Test(Saving.Guid_key_inserted_as_assigned, "postgres"),
        Test(Saving.Generated_on_update_read_back, "postgres"),
        Test(Saving.Update_sets_only_the_changed_column, "postgres"),
        Test(Saving.Delete_then_insert_same_unique_value, "postgres"),
        Test(Saving.Find_selects_and_tracks, "postgres"),
        Test(Saving.Cast_columns_round_trip, "postgres"),
        Test(Saving.Defaults_only_insert, "postgres"),
        Test(Saving.Schemas_are_dropped, "postgres"),
        Test(SavingFailures.Zero_row_update_commits_nothing, "postgres"),
        Test(SavingFailures.Unique_violation_commits_nothing, "postgres"),
        Test(SavingFailures.Deferred_constraint_fails_a_lone_save, "postgres"),
        Test(SavingFailures.Cancel_a_lock_blocked_update, "postgres"),
        Test(ContextTransactions.Isolation_level_and_outcomes, "postgres"),
        Test(ContextTransactions.Failed_save_in_transaction_rolls_back_to_savepoint, "postgres"),
        Test(ReadmeSaving.Saving_sample, "postgres"),
#endif
    ];

    public static BehaviourTest Test(Func<DatabaseServer, CancellationToken, Task> method, params string[] providers)
    {
        ArgumentNullException.ThrowIfNull(method);
        return new BehaviourTest(method.Method.Name, method, providers);
    }
}
