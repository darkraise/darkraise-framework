#if DATA_DRIVER_POSTGRES
namespace Darkraise.Data.Testing.Behaviour.Postgres;

/// <summary>
/// Every ORM row still under <c>Behaviour/Postgres</c>, by row name: why it runs on PostgreSQL alone, or
/// <c>moves in Task &lt;n&gt;</c> while the MySQL provider epic has not moved it to <c>Behaviour/Orm</c> yet.
/// <c>NeutralInventoryTests</c> holds the list to the registered rows.
/// </summary>
public static class PostgresOnlyRows
{
    public static IReadOnlyDictionary<string, string> Reasons { get; } =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Schema_and_round_trip"] = "xmin",
            ["Row_version_in_queries"] = "reads PostgreSQL's xmin row version in queries",
            ["Repeatable_read_is_a_failed_save"] =
                "PostgreSQL's REPEATABLE READ fails a stale update with 40001; MySQL's is Mysql_row_versions_reload_in_repeatable_read",
            ["Isolation_level_and_outcomes"] = "calls current_setting, a PostgreSQL function",
            ["Save_graph_SkippedInsert"] = "a PL/pgSQL trigger skips the insert; a MySQL trigger cannot skip a row",
            ["Save_graph_SkippedInsert_round_trip"] = "a PL/pgSQL trigger skips the insert; a MySQL trigger cannot skip a row",
            ["Query_dates_Members"] =
                "reads timestamp with time zone under a non-UTC session zone; MySQL's datetime(6) carries no zone (decision 6)",
            ["Jobs_statements_change_the_rows_their_predicates_name"] = "moves in Task 21",
            ["Jobs_bounded_reads_use_their_indexes"] = "moves in Task 21",
            ["Jobs_transactions_take_at_most_two_savepoints"] = "moves in Task 21",
            ["Jobs_two_pollers_return_each_due_job_once"] = "moves in Task 21",
            ["Jobs_a_requeue_takes_jobs_at_or_before_the_threshold"] = "moves in Task 21",
            ["Jobs_a_renewal_between_the_sweeps_read_and_write_keeps_the_job"] = "moves in Task 21",
            ["Jobs_two_sweeps_return_each_abandoned_job_once"] = "moves in Task 21",
            ["Jobs_a_batch_that_fails_midway_returns_what_it_changed"] = "moves in Task 21",
            ["Jobs_sixteen_fetchers_claim_each_job_once"] = "moves in Task 21",
            ["Jobs_a_fetch_gives_up_after_thirty_three_lost_races"] = "moves in Task 21",
            ["Jobs_a_job_requeued_for_a_retry_is_not_claimed_from_a_stale_read"] = "moves in Task 21",
            ["Jobs_a_fetch_returns_the_oldest_enqueued_job"] = "moves in Task 21",
            ["Jobs_contract_CreateJob_And_GetJob_RoundTrip"] = "moves in Task 21",
            ["Jobs_contract_GetJob_NonExistent_ReturnsNull"] = "moves in Task 21",
            ["Jobs_contract_UpdateJob_ChangesState"] = "moves in Task 21",
            ["Jobs_contract_UpdateJob_WithStaleExpectedState_IsRejected"] = "moves in Task 21",
            ["Jobs_contract_DeleteJob_RemovesJob"] = "moves in Task 21",
            ["Jobs_contract_GetJobsByState_FiltersCorrectly"] = "moves in Task 21",
            ["Jobs_contract_FetchNextJob_ClaimsJob"] = "moves in Task 21",
            ["Jobs_contract_FetchNextJob_NoJobs_ReturnsNull"] = "moves in Task 21",
            ["Jobs_contract_FetchNextJob_AlreadyProcessing_SkipsIt"] = "moves in Task 21",
            ["Jobs_contract_GetDueScheduledJobs_ReturnsDueJobs"] = "moves in Task 21",
            ["Jobs_contract_GetJobsReadyForRetry_ReturnsReadyJobs"] = "moves in Task 21",
            ["Jobs_contract_GetContinuations_ReturnsContinuations"] = "moves in Task 21",
            ["Jobs_contract_GetStatistics_ReturnsCorrectCounts"] = "moves in Task 21",
            ["Jobs_contract_GetStatisticsAsync_CountsCancelledJobs"] = "moves in Task 21",
            ["Jobs_contract_UpsertRecurringJob_And_GetRecurringJob_RoundTrip"] = "moves in Task 21",
            ["Jobs_contract_GetAllRecurringJobs_ReturnsAll"] = "moves in Task 21",
            ["Jobs_contract_DeleteRecurringJob_RemovesIt"] = "moves in Task 21",
            ["Jobs_contract_AddHistoryEntry_And_GetHistory_RoundTrip"] = "moves in Task 21",
            ["Jobs_contract_PurgeJobs_RemovesOldCompletedJobs"] = "moves in Task 21",
            ["Jobs_contract_PurgeJobs_RemovesDeletedJobs"] = "moves in Task 21",
            ["Jobs_contract_PurgeJobsAsync_PurgesCancelledJobsOnTheCompletedSchedule"] = "moves in Task 21",
            ["Jobs_contract_Fetch_sets_a_new_claim_and_heartbeat"] = "moves in Task 21",
            ["Jobs_contract_An_update_under_a_stale_claim_is_refused"] = "moves in Task 21",
            ["Jobs_contract_An_update_out_of_Processing_clears_the_claim"] = "moves in Task 21",
            ["Jobs_contract_An_update_that_stays_Processing_keeps_the_later_heartbeat"] = "moves in Task 21",
            ["Jobs_contract_Renew_writes_only_the_heartbeat"] = "moves in Task 21",
            ["Jobs_contract_Renew_returns_false_once_the_claim_is_gone_requeued"] = "moves in Task 21",
            ["Jobs_contract_Renew_returns_false_once_the_claim_is_gone_requeued_and_fetched_again"] = "moves in Task 21",
            ["Jobs_contract_Renew_returns_false_once_the_claim_is_gone_deleted"] = "moves in Task 21",
            ["Jobs_contract_Renew_returns_false_once_the_claim_is_gone_updated_to_Deleted"] = "moves in Task 21",
            ["Jobs_contract_Requeue_takes_jobs_at_or_before_the_threshold"] = "moves in Task 21",
            ["Jobs_contract_A_renewal_racing_a_requeue_ends_in_one_of_two_states"] = "moves in Task 21",
            ["Jobs_contract_TryAdvance_is_refused_when_the_record_moved_or_is_gone_moved"] = "moves in Task 21",
            ["Jobs_contract_TryAdvance_is_refused_when_the_record_moved_or_is_gone_gone"] = "moves in Task 21",
            ["Jobs_a_server_runs_an_enqueued_job_to_succeeded"] = "moves in Task 21",
            ["Jobs_two_servers_run_each_of_fifty_jobs_once"] = "moves in Task 21",
            ["Jobs_registration_wires_retries_and_the_two_loggers"] = "moves in Task 21",
            ["Jobs_a_purge_deletes_jobs_with_their_history"] = "moves in Task 21",
            ["Jobs_a_job_that_left_the_predicate_keeps_its_row_and_history"] = "moves in Task 21",
            ["Jobs_a_purge_batch_is_one_read_committed_transaction"] = "moves in Task 21",
            ["Jobs_the_store_is_a_job_storage"] = "moves in Task 21",
            ["Jobs_readme_sample_runs"] = "moves in Task 21",
            ["Jobs_state_pages_are_newest_first_with_id_as_the_tie_break"] = "moves in Task 21",
            ["Jobs_history_is_returned_in_insertion_order"] = "moves in Task 21",
            ["Jobs_due_retry_and_continuation_reads_follow_the_file_stores_predicates"] = "moves in Task 21",
            ["Jobs_statistics_count_each_state_and_the_recurring_jobs"] = "moves in Task 21",
            ["Jobs_a_concurrent_upsert_of_a_new_id_stores_one_row"] = "moves in Task 21",
            ["Jobs_an_upsert_gives_up_after_three_rounds"] = "moves in Task 21",
            ["Jobs_auto_create_makes_the_tables_on_the_first_operation"] = "moves in Task 21",
            ["Jobs_without_auto_create_runs_no_ddl"] = "moves in Task 21",
            ["Jobs_refuses_tables_without_the_claim_columns"] = "moves in Task 21",
            ["Jobs_create_get_and_delete_round_trip"] = "moves in Task 21",
            ["Jobs_two_prefixes_use_their_own_tables"] = "moves in Task 21",
            ["Jobs_a_failed_first_use_is_tried_again"] = "moves in Task 21",
            ["Jobs_an_update_under_a_stale_state_or_claim_changes_nothing"] = "moves in Task 21",
            ["Jobs_an_update_out_of_processing_clears_the_claim"] = "moves in Task 21",
            ["Jobs_an_update_that_stays_processing_keeps_the_later_heartbeat"] = "moves in Task 21",
            ["Jobs_a_renewal_writes_only_the_heartbeat"] = "moves in Task 21",
            ["Jobs_of_two_advances_with_one_expectation_one_wins"] = "moves in Task 21",
            ["Array_hole_with_nulls"] =
                "sends an array hole, which MySQL has no parameter for (MySqlRawSqlTests holds the refusal)",
            ["Citext_needs_cast_uncomposed"] = "reads PostgreSQL's citext type uncomposed",
            ["Insert_returning_uncomposed"] = "sends INSERT ... RETURNING, which MySQL has no form of",
            ["Sample"] = "the PostgreSQL driver's README sample",
            ["Raw_sql_sample"] = "runs the README's PostgreSQL raw SQL sample (serial, SET); the MySQL README row is Task 26's",
            ["Cast_columns_round_trip"] = "maps PostgreSQL's jsonb and citext store types",
            ["Schemas_are_dropped"] = "checks that a PostgreSQL scope's schema is dropped, through pg_namespace",
            ["Deferred_constraint_fails_a_lone_save"] =
                "uses a deferrable constraint and a PL/pgSQL trigger, which MySQL has not",
            ["Schema_sample"] =
                "the README's schema sample is PostgreSQL's code block: UsePostgres and the maintenance database postgres",
            ["Dependent_view_blocks_delete"] = "PostgreSQL refuses to drop a table a view depends on (2BP01); MySQL drops it",
            ["Database_mode"] =
                "checks PostgreSQL's missing-database error (3D000) and pg_database; MySQL's managed database is Mysql_schema_creation_managed_database_and_schemas",
            ["Database_drop_refused_while_connected"] = "PostgreSQL refuses to drop a database in use (55006); MySQL drops it",
            ["Long_names"] =
                "a 66-byte name is over PostgreSQL's limit only; MySqlStoreTypeTests holds MySQL's 64-character refusal",
            ["Recovery_of_an_aborted_transaction"] = "tests PostgreSQL's aborted transaction (25P02), a state MySQL has not",
            ["a16_transactions_run_at_their_level_and_commit_or_roll_back_their_saves"] =
                "calls current_setting, a PostgreSQL function",
            ["a18_disposing_a_context_in_a_transaction_returns_a_connection_with_none_open"] =
                "counts idle-in-transaction sessions in pg_stat_activity, a PostgreSQL view",
            ["a23_jsonb_citext_numeric_and_varchar_columns_round_trip_and_default_only_inserts_work"] =
                "maps PostgreSQL's jsonb and citext store types",
            ["a26_the_saving_tests_run_twice_in_a_row_and_leave_no_schema_behind"] =
                "checks pg_namespace for schemas a saving run left behind",
            ["a35_a_deferred_violation_and_a_skipped_insert_fail_a_one_statement_save"] =
                "uses a deferrable constraint and a PL/pgSQL trigger, which MySQL has not",
            ["a28_date_and_time_members_under_a_non_utc_session_zone"] =
                "reads timestamp with time zone under a non-UTC session zone; MySQL's datetime(6) carries no zone (decision 6)",
            ["a1_fromsql_returns_the_matching_books_tracked_with_the_year_as_parameter_1"] =
                "asserts PostgreSQL's command text; Behaviour/Orm/RawQuerying.FromSql_tracks_and_parameterizes runs the behaviour on every provider",
            ["a2_fromsqlraw_and_sqlqueryraw_send_each_argument_as_a_parameter_in_placeholder_order"] =
                "asserts PostgreSQL's command text; Behaviour/Orm/RawQuerying.FromSqlRaw_orders_arguments_and_braces runs the behaviour on every provider",
            ["a4_a_composed_raw_root_is_a_derived_table_and_returns_what_linq_to_objects_returns"] =
                "asserts PostgreSQL's command text; Behaviour/Orm/RawQuerying.Composed_matches_linq runs the behaviour on every provider",
            ["a5_an_uncomposed_raw_text_is_sent_as_written_and_columns_are_read_by_name"] =
                "asserts PostgreSQL's command text; Behaviour/Orm/RawQuerying.Uncomposed_reads_by_name runs the behaviour on every provider",
            ["a6_one_text_with_other_hole_values_reuses_its_cache_entry_and_a_null_hole_is_untyped"] =
                "asserts PostgreSQL's command text; Behaviour/Orm/RawQuerying.Cache_and_null_hole runs the behaviour on every provider",
            ["a8_sqlquery_maps_an_unregistered_class_a_keyless_type_and_a_scalar_and_never_tracks"] =
                "asserts PostgreSQL's command text; Behaviour/Orm/RawQuerying.SqlQuery_types runs the behaviour on every provider",
            ["a9_a_keyless_type_reads_its_view_through_its_set_and_a_view_less_one_only_through_raw_sql"] =
                "asserts PostgreSQL's command text; Behaviour/Orm/RawQuerying.Keyless_view runs the behaviour on every provider",
            ["a10_executesql_returns_the_rows_affected_and_uses_the_user_transaction"] =
                "asserts PostgreSQL's command text; Behaviour/Orm/RawExecuting.Rows_affected_and_rollback runs the behaviour on every provider",
            ["a11_ensurecreated_creates_every_model_table_on_an_empty_schema_and_a_second_call_runs_no_ddl"] =
                "asserts PostgreSQL's command text; Behaviour/Orm/SchemaCreation.Creates_then_round_trips runs the behaviour on every provider",
            ["a12_ensurecreated_with_only_some_tables_throws_naming_them_and_creates_nothing"] =
                "asserts PostgreSQL's command text; Behaviour/Orm/SchemaCreation.Some_tables_refused runs the behaviour on every provider",
            ["a13_ensuredeleted_drops_exactly_the_model_tables_and_never_a_schema"] =
                "asserts PostgreSQL's command text; Behaviour/Orm/SchemaCreation.Deletes_only_model_tables runs the behaviour on every provider",
            ["a14_a_dependent_view_the_model_does_not_own_makes_ensuredeleted_fail_with_every_table_present"] =
                "a PostgreSQL view blocks DROP TABLE of its table; a MySQL view does not",
            ["a15_manage_database_creates_a_missing_database_with_its_tables_and_drops_it"] =
                "PostgreSQL's ManageDatabase through the maintenance database; MySQL's runs in Behaviour/MySql/SchemaCreation",
            ["a16_a_database_with_another_session_is_not_dropped_and_no_database_is_touched_without_manage_database"] =
                "PostgreSQL's ManageDatabase through the maintenance database; MySQL's runs in Behaviour/MySql/SchemaCreation",
            ["a18_golden_ddl_writes_each_column_key_index_and_schema_form_as_the_design_states"] =
                "golden PostgreSQL DDL text and schema-qualified tables",
            ["a19_a_long_convention_name_is_shortened_and_a_long_explicit_name_fails_before_any_statement"] =
                "PostgreSQL's 63-byte identifier limit",
            ["a23_an_array_hole_with_null_elements_reaches_the_server_in_order"] =
                "sends an array hole, which MySQL has no parameter for (MySqlRawSqlTests holds the refusal)",
            ["a24_executesqlraw_without_arguments_runs_a_script_and_with_a_hole_one_statement"] =
                "asserts PostgreSQL's command text; Behaviour/Orm/RawExecuting.Script_sums_and_holes_are_one_statement runs the behaviour on every provider",
            ["a25_executesqlraw_with_a_token_binds_the_token_and_sends_no_parameter"] =
                "asserts PostgreSQL's command text; Behaviour/Orm/RawExecuting.Token_binds runs the behaviour on every provider",
            ["a26_a_failing_executesql_in_a_user_transaction_leaves_the_transaction_usable"] =
                "asserts PostgreSQL's command text; Behaviour/Orm/RawExecuting.Failure_keeps_transaction_usable runs the behaviour on every provider",
            ["a27_two_concurrent_ensurecreated_calls_both_complete_one_true_and_one_false"] =
                "asserts PostgreSQL's command text; Behaviour/Orm/SchemaCreation.Concurrent_creates runs the behaviour on every provider",
            ["a28_an_alias_that_differs_from_a_mapped_column_only_in_case_fails_naming_the_column"] =
                "asserts PostgreSQL's command text; Behaviour/Orm/RawQuerying.Uncomposed_reads_by_name runs the behaviour on every provider",
            ["a31_an_uncomposed_insert_returning_whose_connection_breaks_is_sent_once_with_outcome_unknown"] =
                "sends INSERT ... RETURNING, which MySQL has no form of",
            ["a32_an_uncomposed_read_of_a_citext_column_fails_naming_it_and_a_composed_one_reads_it"] =
                "reads PostgreSQL's citext type uncomposed",
        };
}
#endif
