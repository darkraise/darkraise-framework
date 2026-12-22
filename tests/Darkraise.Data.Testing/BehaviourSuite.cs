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
#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL || DATA_DRIVER_SQLSERVER
        Neutral(Behaviour.Orm.Scope.Round_trip_through_scope),
        Neutral(Behaviour.Orm.Model.Entities_round_trip_through_the_binders),
        Neutral(Behaviour.Orm.Model.Narrowing_enums_out_of_range_throw),
        Neutral(Behaviour.Orm.Saving.Insert_reads_back_keys_and_defaults),
        Neutral(Behaviour.Orm.Saving.Guid_key_inserted_as_assigned),
        Neutral(Behaviour.Orm.Saving.Generated_on_update_read_back),
        Neutral(Behaviour.Orm.Saving.Update_sets_only_the_changed_column),
        Neutral(Behaviour.Orm.Saving.Delete_then_insert_same_unique_value),
        Neutral(Behaviour.Orm.Saving.Find_selects_and_tracks),
        Neutral(Behaviour.Orm.Saving.Defaults_only_insert),
        Neutral(Behaviour.Orm.Saving.Graph_with_generated_keys),
        Neutral(Behaviour.Orm.SavingFailures.Zero_row_update_commits_nothing),
        Neutral(Behaviour.Orm.SavingFailures.Unique_violation_commits_nothing),
        Neutral(Behaviour.Orm.SavingFailures.Cancel_a_lock_blocked_update),
        Neutral(Behaviour.Orm.SavingFailures.Failed_last_statement_commits_nothing),
        Neutral(Behaviour.Orm.ContextTransactions.Failed_save_in_transaction_rolls_back_to_savepoint),
        Neutral(Behaviour.Orm.ContextTransactions.Constraint_failure_keeps_transaction),
        Neutral(Behaviour.Orm.ContextSavingServerAcceptance.a10_and_a11_a_failed_save_commits_none_of_its_statements),
        Neutral(
            Behaviour
                .Orm
                .ContextSavingServerAcceptance
                .a31_a_save_blocked_on_a_row_lock_ends_within_five_seconds_of_its_cancellation
        ),
        Neutral(Behaviour.Orm.ContextSavingServerAcceptance.a32_a_failed_save_in_a_user_transaction_is_undone_to_its_savepoint),
        Neutral(Behaviour.Orm.Querying.Sees_uncommitted_rows),
        Neutral(
            Behaviour.Orm.LinqQueriesServerAcceptance.a21_a_query_in_a_user_transaction_sees_the_rows_the_transaction_inserted
        ),
        Neutral(Behaviour.Orm.BulkStatements.Chained_setters),
        Neutral(Behaviour.Orm.BulkStatements.Self_read_beside_others),
        Neutral(Behaviour.Orm.BulkStatements.Keyed_self_read_and_joined_column),
        Neutral(Behaviour.Orm.BulkExecution.Tracker_and_transactions),
        Neutral(Behaviour.Orm.BulkExecution.Server_refusals),
        Neutral(Behaviour.Orm.BulkExecution.Tokens),
        Neutral(Behaviour.Orm.BulkExecution.Between_savepoints),
        Neutral(Behaviour.Orm.BulkExecution.Under_a_lock),
        Neutral(Behaviour.Orm.BulkStatements.Direct_forms),
        Neutral(Behaviour.Orm.BulkStatements.Include_and_keyless),
        Neutral(Behaviour.Orm.BulkStatements.Keyed_forms),
        Neutral(Behaviour.Orm.CollectionQueries.Query_collections_PagedSelectMany),
        Neutral(Behaviour.Orm.CollectionQueries.Query_collections_Projected),
        Neutral(Behaviour.Orm.CollectionQueries.Query_collections_OneElement),
        Neutral(Behaviour.Orm.CollectionQueries.Query_collections_AfterTheSelect),
        Neutral(Behaviour.Orm.CollectionQueries.Query_collections_Tracking),
        Neutral(Behaviour.Orm.CollectionQueries.Query_collections_PerGroup),
        Neutral(Behaviour.Orm.CollectionQueries.Query_collections_ScalarKinds),
        Neutral(Behaviour.Orm.CollectionQueries.Query_collections_Concatenated),
        Neutral(Behaviour.Orm.ConcurrencyTokens.Application_token_conflicts),
        Neutral(Behaviour.Orm.ConcurrencyTokens.Row_version_conflicts),
        Neutral(Behaviour.Orm.ConcurrencyTokens.Nullable_token),
        Neutral(Behaviour.Orm.ConcurrencyTokens.Cycles_of_row_versioned_rows),
        Neutral(Behaviour.Orm.ConflictResolution.Client_wins),
        Neutral(Behaviour.Orm.ConflictResolution.Database_wins),
        Neutral(Behaviour.Orm.ConflictResolution.Merge),
        Neutral(Behaviour.Orm.ConflictResolution.The_documented_loop),
        Neutral(Behaviour.Orm.ConflictResolution.Database_values_and_reload),
        Neutral(Behaviour.Orm.GroupingQueries.Ledger_seed_round_trips),
        Neutral(Behaviour.Orm.GroupingQueries.Query_grouping_Aggregates),
        Neutral(Behaviour.Orm.GroupingQueries.Query_grouping_HavingAndPaging),
        Neutral(Behaviour.Orm.GroupingQueries.Query_subqueries_Predicates),
        Neutral(Behaviour.Orm.GroupingQueries.Query_subqueries_OneElement),
        Neutral(Behaviour.Orm.GroupingQueries.Query_captured_Queries),
        Neutral(Behaviour.Orm.GroupingQueries.Query_grouping_SubqueryOverGroups),
        Neutral(Behaviour.Orm.GroupingQueries.Query_sets_Operations),
        Neutral(Behaviour.Orm.GroupingQueries.Query_equality_Entities),
        Neutral(Behaviour.Orm.ReadmeQueries.Query_sample),
        Neutral(Behaviour.Orm.ReadmeQueries.Grouping),
        Neutral(Behaviour.Orm.ReadmeQueries.Subqueries),
        Neutral(Behaviour.Orm.ReadmeQueries.Bulk),
        Neutral(Behaviour.Orm.ReadmeRelationships.Relationships_sample),
        Neutral(Behaviour.Orm.ReadmeRelationships.Include_sample),
        Neutral(Behaviour.Orm.ReadmeRelationships.Explicit_loading_sample),
        Neutral(Behaviour.Orm.ReadmeSaving.Saving_sample),
        Neutral(Behaviour.Orm.ReadmeSaving.Concurrency),
        Neutral(Behaviour.Orm.ReadmeSaving.Savepoints),
        Neutral(Behaviour.Orm.RelationshipQueries.Query_graph_NavigationJoins),
        Neutral(Behaviour.Orm.RelationshipQueries.Query_graph_JoinForms),
        Neutral(Behaviour.Orm.RelationshipQueries.Query_graph_Include),
        Neutral(Behaviour.Orm.RelationshipQueries.Query_graph_FilteredInclude),
        Neutral(Behaviour.Orm.RelationshipQueries.Query_graph_SplitQuery),
        Neutral(Behaviour.Orm.RelationshipQueries.Query_graph_ExplicitLoading),
        Neutral(Behaviour.Orm.RelationshipQueries.Query_graph_ShadowKeyQuery),
        Neutral(Behaviour.Orm.Relationships.Save_graph_GraphInsert),
        Neutral(Behaviour.Orm.Relationships.Save_graph_GraphInsert_round_trip),
        Neutral(Behaviour.Orm.Relationships.Save_graph_Fixup),
        Neutral(Behaviour.Orm.Relationships.Save_graph_NavigationChanges),
        Neutral(Behaviour.Orm.Relationships.Save_graph_NavigationChanges_round_trip),
        Neutral(Behaviour.Orm.Relationships.Save_graph_Cascade),
        Neutral(Behaviour.Orm.Relationships.Save_graph_Cascade_round_trip),
        Neutral(Behaviour.Orm.Relationships.Save_graph_SetNullAndRestrict),
        Neutral(Behaviour.Orm.Relationships.Save_graph_SetNullAndRestrict_round_trip),
        Neutral(Behaviour.Orm.Relationships.Save_graph_Severed),
        Neutral(Behaviour.Orm.Relationships.Save_graph_Severed_round_trip),
        Neutral(Behaviour.Orm.Relationships.Save_graph_Cycles),
        Neutral(Behaviour.Orm.Relationships.Save_graph_Cycles_round_trip),
        Neutral(Behaviour.Orm.Relationships.Save_graph_ShadowKeys),
        Neutral(Behaviour.Orm.Relationships.Save_graph_ShadowKeys_round_trip),
        Neutral(Behaviour.Orm.Relationships.Save_graph_ManyToMany),
        Neutral(Behaviour.Orm.Relationships.Save_graph_ManyToMany_round_trip),
        Neutral(Behaviour.Orm.Relationships.Save_graph_ChainFailures),
        Neutral(Behaviour.Orm.Relationships.Save_graph_ChainFailures_round_trip),
        Neutral(Behaviour.Orm.Relationships.Save_graph_ForeignKeyViolation),
        Neutral(Behaviour.Orm.Relationships.Save_graph_ForeignKeyViolation_round_trip),
        Neutral(Behaviour.Orm.SchemaCreation.Some_tables_refused),
        Neutral(Behaviour.Orm.SchemaCreation.Deletes_only_model_tables),
        Neutral(Behaviour.Orm.SchemaCreation.Concurrent_creates),
        Neutral(Behaviour.Orm.SchemaCreation.Creates_then_round_trips),
        Neutral(Behaviour.Orm.RawExecuting.Rows_affected_and_rollback),
        Neutral(Behaviour.Orm.RawExecuting.Script_sums_and_holes_are_one_statement),
        Neutral(Behaviour.Orm.RawExecuting.Token_binds),
        Neutral(Behaviour.Orm.RawExecuting.Failure_keeps_transaction_usable),
        Neutral(Behaviour.Orm.RawQuerying.FromSql_tracks_and_parameterizes),
        Neutral(Behaviour.Orm.RawQuerying.FromSqlRaw_orders_arguments_and_braces),
        Neutral(Behaviour.Orm.RawQuerying.Composed_matches_linq),
        Neutral(Behaviour.Orm.RawQuerying.Uncomposed_reads_by_name),
        Neutral(Behaviour.Orm.RawQuerying.Cache_and_null_hole),
        Neutral(Behaviour.Orm.RawQuerying.SqlQuery_types),
        Neutral(Behaviour.Orm.RawQuerying.Keyless_view),
        Neutral(Behaviour.Orm.UserSavepoints.Rollback_and_release),
        Neutral(Behaviour.Orm.UserSavepoints.Saves_between_savepoints),
        Neutral(Behaviour.Orm.ContextSavingServerAcceptance.a29_the_readme_sample_runs_against_the_server),
        Neutral(Behaviour.Orm.ContextSavingServerAcceptance.a1_insert_writes_one_row_per_entity_and_reads_back_the_generated_key),
        Neutral(
            Behaviour
                .Orm
                .ContextSavingServerAcceptance
                .a3_defaults_are_omitted_at_the_clr_default_and_generated_columns_are_never_written
        ),
        Neutral(
            Behaviour
                .Orm
                .ContextSavingServerAcceptance
                .a4_an_update_sets_exactly_the_changed_column_and_an_unchanged_entity_sends_nothing
        ),
        Neutral(
            Behaviour.Orm.ContextSavingServerAcceptance.a9_one_save_can_delete_a_row_and_insert_another_with_the_same_unique_value
        ),
        Neutral(
            Behaviour
                .Orm
                .ContextSavingServerAcceptance
                .a21_an_out_of_range_enum_in_a_row_carries_its_value_only_with_sensitive_logging
        ),
        Neutral(Behaviour.Orm.DataGroupingSubqueriesServerAcceptance.a1_group_by_aggregates_equal_linq_to_objects),
        Neutral(Behaviour.Orm.DataGroupingSubqueriesServerAcceptance.a2_group_key_shapes_equal_linq_to_objects),
        Neutral(Behaviour.Orm.DataGroupingSubqueriesServerAcceptance.a3_filtered_and_distinct_aggregates_equal_linq_to_objects),
        Neutral(Behaviour.Orm.DataGroupingSubqueriesServerAcceptance.a4_having_paging_and_counting_groups),
        Neutral(Behaviour.Orm.DataGroupingSubqueriesServerAcceptance.a8_collection_subqueries_in_predicates_and_projections),
        Neutral(Behaviour.Orm.DataGroupingSubqueriesServerAcceptance.a9_contains_over_a_subquery_matches_nulls_as_linq_does),
        Neutral(Behaviour.Orm.DataGroupingSubqueriesServerAcceptance.a10_first_in_a_subquery),
        Neutral(Behaviour.Orm.DataGroupingSubqueriesServerAcceptance.a11_single_in_a_subquery_fails_with_21000_on_a_second_row),
        Neutral(Behaviour.Orm.DataGroupingSubqueriesServerAcceptance.a12_subqueries_that_page_distinct_join_group_or_combine),
        Neutral(Behaviour.Orm.DataGroupingSubqueriesServerAcceptance.a13_group_join_groups_reduced_in_the_result_selector),
        Neutral(Behaviour.Orm.DataGroupingSubqueriesServerAcceptance.a14_captured_queries_equal_linq_to_objects),
        Neutral(Behaviour.Orm.DataGroupingSubqueriesServerAcceptance.a16_paged_select_many_inners),
        Neutral(Behaviour.Orm.DataGroupingSubqueriesServerAcceptance.a18_collections_in_a_projection_in_one_statement),
        Neutral(Behaviour.Orm.DataGroupingSubqueriesServerAcceptance.a19_collections_in_a_projection_kinds),
        Neutral(Behaviour.Orm.DataGroupingSubqueriesServerAcceptance.a20_collections_in_a_projection_tracking),
        Neutral(Behaviour.Orm.DataGroupingSubqueriesServerAcceptance.a21_one_element_of_a_collection_in_a_projection),
        Neutral(Behaviour.Orm.DataGroupingSubqueriesServerAcceptance.a22_operators_after_a_collection_select),
        Neutral(Behaviour.Orm.DataGroupingSubqueriesServerAcceptance.a23_top_n_per_group_in_one_statement),
        Neutral(
            Behaviour
                .Orm
                .DataGroupingSubqueriesServerAcceptance
                .a24_a_paged_group_source_is_refused_for_elements_and_counts_for_aggregates
        ),
        Neutral(Behaviour.Orm.DataGroupingSubqueriesServerAcceptance.a26_entity_equality_compares_keys),
        Neutral(Behaviour.Orm.DataGroupingSubqueriesServerAcceptance.a29_groups_by_date_parts),
        Neutral(Behaviour.Orm.DataGroupingSubqueriesServerAcceptance.a35_a_subquery_over_the_groups_of_a_grouped_select),
        Neutral(Behaviour.Orm.DataGroupingSubqueriesServerAcceptance.a6_set_operations_equal_linq_to_objects),
        Neutral(Behaviour.Orm.JobStoreSchema.Jobs_auto_create_makes_the_tables_on_the_first_operation),
        Neutral(Behaviour.Orm.JobStoreSchema.Jobs_without_auto_create_runs_no_ddl),
        Neutral(Behaviour.Orm.JobStoreSchema.Jobs_refuses_tables_without_the_claim_columns),
        Neutral(Behaviour.Orm.JobStoreSchema.Jobs_create_get_and_delete_round_trip),
        Neutral(Behaviour.Orm.JobStoreSchema.Jobs_two_prefixes_use_their_own_tables),
        Neutral(Behaviour.Orm.JobStoreSchema.Jobs_a_failed_first_use_is_tried_again),
        Neutral(Behaviour.Orm.JobStoreReads.Jobs_state_pages_are_newest_first_with_id_as_the_tie_break),
        Neutral(Behaviour.Orm.JobStoreReads.Jobs_history_is_returned_in_insertion_order),
        Neutral(Behaviour.Orm.JobStoreReads.Jobs_due_retry_and_continuation_reads_follow_the_file_stores_predicates),
        Neutral(Behaviour.Orm.JobStoreReads.Jobs_statistics_count_each_state_and_the_recurring_jobs),
        Neutral(Behaviour.Orm.JobStoreReads.Jobs_a_concurrent_upsert_of_a_new_id_stores_one_row),
        Neutral(Behaviour.Orm.JobStoreReads.Jobs_an_upsert_gives_up_after_three_rounds),
        Neutral(Behaviour.Orm.JobStoreWrites.Jobs_an_update_under_a_stale_state_or_claim_changes_nothing),
        Neutral(Behaviour.Orm.JobStoreWrites.Jobs_an_update_out_of_processing_clears_the_claim),
        Neutral(Behaviour.Orm.JobStoreWrites.Jobs_an_update_that_stays_processing_keeps_the_later_heartbeat),
        Neutral(Behaviour.Orm.JobStoreWrites.Jobs_a_renewal_writes_only_the_heartbeat),
        Neutral(Behaviour.Orm.JobStoreWrites.Jobs_of_two_advances_with_one_expectation_one_wins),
        Neutral(Behaviour.Orm.JobStoreClaims.Jobs_sixteen_fetchers_claim_each_job_once),
        Neutral(Behaviour.Orm.JobStoreClaims.Jobs_a_fetch_gives_up_after_thirty_three_lost_races),
        Neutral(Behaviour.Orm.JobStoreClaims.Jobs_a_job_requeued_for_a_retry_is_not_claimed_from_a_stale_read),
        Neutral(Behaviour.Orm.JobStoreClaims.Jobs_a_fetch_returns_the_oldest_enqueued_job),
        Neutral(Behaviour.Orm.JobStoreBatches.Jobs_two_pollers_return_each_due_job_once),
        Neutral(Behaviour.Orm.JobStoreBatches.Jobs_a_requeue_takes_jobs_at_or_before_the_threshold),
        Neutral(Behaviour.Orm.JobStoreBatches.Jobs_a_renewal_between_the_sweeps_read_and_write_keeps_the_job),
        Neutral(Behaviour.Orm.JobStoreBatches.Jobs_two_sweeps_return_each_abandoned_job_once),
        Neutral(Behaviour.Orm.JobStoreBatches.Jobs_a_batch_that_fails_midway_returns_what_it_changed),
        Neutral(Behaviour.Orm.JobStorePurge.Jobs_a_purge_deletes_jobs_with_their_history),
        Neutral(Behaviour.Orm.JobStorePurge.Jobs_a_job_that_left_the_predicate_keeps_its_row_and_history),
        Neutral(Behaviour.Orm.JobStorePurge.Jobs_the_store_is_a_job_storage),
        Neutral(Behaviour.Orm.JobStoreContractRows.Jobs_contract_CreateJob_And_GetJob_RoundTrip),
        Neutral(Behaviour.Orm.JobStoreContractRows.Jobs_contract_GetJob_NonExistent_ReturnsNull),
        Neutral(Behaviour.Orm.JobStoreContractRows.Jobs_contract_UpdateJob_ChangesState),
        Neutral(Behaviour.Orm.JobStoreContractRows.Jobs_contract_UpdateJob_WithStaleExpectedState_IsRejected),
        Neutral(Behaviour.Orm.JobStoreContractRows.Jobs_contract_DeleteJob_RemovesJob),
        Neutral(Behaviour.Orm.JobStoreContractRows.Jobs_contract_GetJobsByState_FiltersCorrectly),
        Neutral(Behaviour.Orm.JobStoreContractRows.Jobs_contract_FetchNextJob_ClaimsJob),
        Neutral(Behaviour.Orm.JobStoreContractRows.Jobs_contract_FetchNextJob_NoJobs_ReturnsNull),
        Neutral(Behaviour.Orm.JobStoreContractRows.Jobs_contract_FetchNextJob_AlreadyProcessing_SkipsIt),
        Neutral(Behaviour.Orm.JobStoreContractRows.Jobs_contract_GetDueScheduledJobs_ReturnsDueJobs),
        Neutral(Behaviour.Orm.JobStoreContractRows.Jobs_contract_GetJobsReadyForRetry_ReturnsReadyJobs),
        Neutral(Behaviour.Orm.JobStoreContractRows.Jobs_contract_GetContinuations_ReturnsContinuations),
        Neutral(Behaviour.Orm.JobStoreContractRows.Jobs_contract_GetStatistics_ReturnsCorrectCounts),
        Neutral(Behaviour.Orm.JobStoreContractRows.Jobs_contract_GetStatisticsAsync_CountsCancelledJobs),
        Neutral(Behaviour.Orm.JobStoreContractRows.Jobs_contract_UpsertRecurringJob_And_GetRecurringJob_RoundTrip),
        Neutral(Behaviour.Orm.JobStoreContractRows.Jobs_contract_GetAllRecurringJobs_ReturnsAll),
        Neutral(Behaviour.Orm.JobStoreContractRows.Jobs_contract_DeleteRecurringJob_RemovesIt),
        Neutral(Behaviour.Orm.JobStoreContractRows.Jobs_contract_AddHistoryEntry_And_GetHistory_RoundTrip),
        Neutral(Behaviour.Orm.JobStoreContractRows.Jobs_contract_PurgeJobs_RemovesOldCompletedJobs),
        Neutral(Behaviour.Orm.JobStoreContractRows.Jobs_contract_PurgeJobs_RemovesDeletedJobs),
        Neutral(Behaviour.Orm.JobStoreContractRows.Jobs_contract_PurgeJobsAsync_PurgesCancelledJobsOnTheCompletedSchedule),
        Neutral(Behaviour.Orm.JobStoreContractRows.Jobs_contract_Fetch_sets_a_new_claim_and_heartbeat),
        Neutral(Behaviour.Orm.JobStoreContractRows.Jobs_contract_An_update_under_a_stale_claim_is_refused),
        Neutral(Behaviour.Orm.JobStoreContractRows.Jobs_contract_An_update_out_of_Processing_clears_the_claim),
        Neutral(Behaviour.Orm.JobStoreContractRows.Jobs_contract_An_update_that_stays_Processing_keeps_the_later_heartbeat),
        Neutral(Behaviour.Orm.JobStoreContractRows.Jobs_contract_Renew_writes_only_the_heartbeat),
        Neutral(Behaviour.Orm.JobStoreContractRows.Jobs_contract_Renew_returns_false_once_the_claim_is_gone_requeued),
        Neutral(
            Behaviour.Orm.JobStoreContractRows.Jobs_contract_Renew_returns_false_once_the_claim_is_gone_requeued_and_fetched_again
        ),
        Neutral(Behaviour.Orm.JobStoreContractRows.Jobs_contract_Renew_returns_false_once_the_claim_is_gone_deleted),
        Neutral(Behaviour.Orm.JobStoreContractRows.Jobs_contract_Renew_returns_false_once_the_claim_is_gone_updated_to_Deleted),
        Neutral(Behaviour.Orm.JobStoreContractRows.Jobs_contract_Requeue_takes_jobs_at_or_before_the_threshold),
        Neutral(Behaviour.Orm.JobStoreContractRows.Jobs_contract_A_renewal_racing_a_requeue_ends_in_one_of_two_states),
        Neutral(Behaviour.Orm.JobStoreContractRows.Jobs_contract_TryAdvance_is_refused_when_the_record_moved_or_is_gone_moved),
        Neutral(Behaviour.Orm.JobStoreContractRows.Jobs_contract_TryAdvance_is_refused_when_the_record_moved_or_is_gone_gone),
        Neutral(Behaviour.Orm.JobStoreEndToEnd.Jobs_a_server_runs_an_enqueued_job_to_succeeded),
        Neutral(Behaviour.Orm.JobStoreEndToEnd.Jobs_two_servers_run_each_of_fifty_jobs_once),
        Neutral(Behaviour.Orm.JobStoreEndToEnd.Jobs_registration_wires_retries_and_the_two_loggers),
        Neutral(Behaviour.Orm.JobStoreReadme.Jobs_readme_sample_runs),
        Neutral(Behaviour.Orm.Querying.Operators_match_linq),
        Neutral(Behaviour.Orm.Querying.Wrapped_queries_match_linq),
        Neutral(Behaviour.Orm.Querying.Null_semantics_match_linq),
        Neutral(Behaviour.Orm.Querying.Contains_lists),
        Neutral(Behaviour.Orm.Querying.Captured_value_twice),
        Neutral(Behaviour.Orm.Querying.Negative_paging),
        Neutral(Behaviour.Orm.Querying.Repeated_closures_match_linq),
        Neutral(Behaviour.Orm.QueryingValues.Strings_match_linq),
        Neutral(Behaviour.Orm.QueryingValues.Collections_match_linq),
        Neutral(Behaviour.Orm.QueryingValues.Enums_match_linq),
        Neutral(Behaviour.Orm.QueryingValues.Casts_on_the_server),
        Neutral(Behaviour.Orm.QueryingValues.Decimal_comparison),
        Neutral(Behaviour.Orm.QueryingValues.Max_of_timestamp),
        Neutral(Behaviour.Orm.QueryingValues.Extra_forms_match_linq),
        Neutral(Behaviour.Orm.QueryingValues.Arithmetic_and_aggregates),
        Neutral(Behaviour.Orm.QueryingValues.Trim_removes_csharp_whitespace),
        Neutral(Behaviour.Orm.QueryingProjections.Constructor_projections_match_linq),
        Neutral(Behaviour.Orm.QueryingProjections.Anonymous_projections_match_linq),
        Neutral(Behaviour.Orm.QueryingProjections.Initializer_projections_match_linq),
        Neutral(Behaviour.Orm.LinqQueriesServerAcceptance.a2_every_operator_group_returns_what_linq_to_objects_returns),
        Neutral(Behaviour.Orm.LinqQueriesServerAcceptance.a3_null_semantics_follow_linq_to_objects),
        Neutral(
            Behaviour.Orm.LinqQueriesServerAcceptance.a6_one_closure_applied_twice_and_two_closures_of_one_lambda_return_linq_rows
        ),
        Neutral(
            Behaviour
                .Orm
                .LinqQueriesServerAcceptance
                .a10_projections_return_the_values_linq_to_objects_returns_and_a_null_target_throws
        ),
        Neutral(Behaviour.Orm.LinqQueriesServerAcceptance.a12_terminal_operators_over_empty_and_boundary_results_follow_linq),
        Neutral(Behaviour.Orm.LinqQueriesServerAcceptance.a13_wrapped_queries_return_what_linq_to_objects_returns),
        Neutral(Behaviour.Orm.LinqQueriesServerAcceptance.a22_casts_and_typed_parameters_return_the_right_rows),
        Neutral(
            Behaviour.Orm.LinqQueriesServerAcceptance.a23_string_members_match_linq_to_objects_including_wildcards_and_whitespace
        ),
        Neutral(
            Behaviour.Orm.LinqQueriesServerAcceptance.a24_contains_over_every_collection_form_returns_what_linq_to_objects_returns
        ),
        Neutral(Behaviour.Orm.LinqQueriesServerAcceptance.a25_enum_comparisons_return_the_right_rows),
        Neutral(
            Behaviour.Orm.LinqQueriesServerAcceptance.a29_concatenation_coalesce_conditional_isnullorempty_and_equals_match_linq
        ),
        Neutral(Behaviour.Orm.LinqQueriesServerAcceptance.a30_a_negative_take_returns_no_rows_and_a_negative_skip_skips_none),
        Neutral(Behaviour.Orm.LinqQueriesServerAcceptance.a31_a_decimal_comparison_returns_the_right_rows),
        Neutral(Behaviour.Orm.LinqQueriesServerAcceptance.a35_the_readme_query_sample_returns_the_rows_the_readme_states),
        Neutral(Behaviour.Orm.RawSqlSchemaServerAcceptance.a3_no_hole_value_appears_in_the_command_text_of_any_raw_api),
        Neutral(
            Behaviour
                .Orm
                .RawSqlSchemaServerAcceptance
                .a17_both_ensure_operations_throw_before_any_io_while_the_context_has_a_transaction
        ),
        Neutral(
            Behaviour
                .Orm
                .RawSqlSchemaServerAcceptance
                .a29_a_generated_property_the_database_cannot_fill_makes_ensurecreated_throw_before_any_statement
        ),
        Neutral(
            Behaviour
                .Orm
                .RawSqlSchemaServerAcceptance
                .a30_keyless_reads_keyless_projections_and_sqlquery_over_a_keyed_entity_leave_the_tracker_empty
        ),
#endif
#if DATA_DRIVER_POSTGRES
        Test(SkippedInserts.Save_graph_SkippedInsert, "postgres"),
        Test(SkippedInserts.Save_graph_SkippedInsert_round_trip, "postgres"),
        Test(Connecting.Opens_from_options_string_and_uri, "postgres"),
        Test(Executing.Select_one_and_parameters, "postgres"),
        Test(Tls.Prefer_validates_when_tls_is_used, "postgres"),
        Test(Tls.Default_mode_rejects_an_untrusted_certificate, "postgres"),
        Test(Tls.Verification_modes, "postgres"),
        Test(Tls.Password_methods, "postgres"),
        Test(Values.Every_kind_and_null_round_trip, "postgres"),
        Test(Values.Timestamps_ignore_the_session_time_zone, "postgres"),
        Test(Values.Untyped_null_is_inferred, "postgres"),
        Test(Arrays.Every_kind_through_unnest_and_any, "postgres"),
        Test(Errors.Unique_violation_and_cast_failure, "postgres"),
        Test(Batches.One_round_trip_and_statement_index, "postgres"),
        Test(Batches.Copy_is_refused, "postgres"),
        Test(Preparing.Deallocate_and_alter_table, "postgres"),
        Test(Transactions.Levels_rollback_and_dispose, "postgres"),
        Test(Transactions.Begin_commits_only_on_commit, "postgres"),
        Test(Transactions.A_refused_begin_runs_no_statement, "postgres"),
        Test(ChainProbes.UpdateOfRowInsertedInSameStatement, "postgres"),
        Test(ChainProbes.UniqueReleaseAndTakeInOneStatement, "postgres"),
        Test(ChainProbes.TriggerSuppressedInsertCountsZero, "postgres"),
        Test(ChainProbes.FailedCheckRollsBack, "postgres"),
        Test(GroupingProbes.Grouped_selects, "postgres"),
        Test(GroupingProbes.Subqueries_of_grouped_selects, "postgres"),
        Test(GroupingProbes.Correlated_subqueries, "postgres"),
        Test(GroupingProbes.Set_operations, "postgres"),
        Test(GroupingProbes.Numbered_joins, "postgres"),
        Test(GroupingProbes.Date_parts, "postgres"),
        Test(ConcurrencyProbes.Xid_casts_on_the_wire, "postgres"),
        Test(ConcurrencyProbes.Row_version_statements, "postgres"),
        Test(ConcurrencyProbes.Row_version_outcomes, "postgres"),
        Test(ConcurrencyProbes.Xmin_within_one_transaction, "postgres"),
        Test(ConcurrencyProbes.Keyed_statements, "postgres"),
        Test(ConcurrencyProbes.Savepoint_rules, "postgres"),
        Test(ConcurrencyProbes.Keyed_update_under_a_lock, "postgres"),
        Test(ConcurrencyTokens.Schema_and_round_trip, "postgres"),
        Test(ConcurrencyTokens.Row_version_in_queries, "postgres"),
        Test(ConcurrencyTokens.Repeatable_read_is_a_failed_save, "postgres"),
        Test(UserSavepoints.Recovery_of_an_aborted_transaction, "postgres"),
        Test(GroupingQueries.Query_dates_Members, "postgres"),
        Test(DataGroupingSubqueriesServerAcceptance.a28_date_and_time_members_under_a_non_utc_session_zone, "postgres"),
        Test(Cancelling.Sleep_timeout_and_token, "postgres"),
        Test(Pooling.Idle_rule_cases, "postgres"),
        Test(Pooling.Concurrent_stress, "postgres"),
        Test(Pooling.Reset_and_advisory_lock, "postgres"),
        Test(Readme.Sample, "postgres"),
        // Qualified: Darkraise.Data.Testing.Model, the namespace, would hide the class.
        Test(CastRule.Every_kind_round_trips_under_its_store_types, "postgres"),
        Test(Saving.Cast_columns_round_trip, "postgres"),
        Test(Saving.Schemas_are_dropped, "postgres"),
        Test(SavingFailures.Deferred_constraint_fails_a_lone_save, "postgres"),
        Test(ContextTransactions.Isolation_level_and_outcomes, "postgres"),
        Test(ContextSavingServerAcceptance.a16_transactions_run_at_their_level_and_commit_or_roll_back_their_saves, "postgres"),
        Test(
            ContextSavingServerAcceptance.a18_disposing_a_context_in_a_transaction_returns_a_connection_with_none_open,
            "postgres"
        ),
        Test(
            ContextSavingServerAcceptance.a23_jsonb_citext_numeric_and_varchar_columns_round_trip_and_default_only_inserts_work,
            "postgres"
        ),
        Test(ContextSavingServerAcceptance.a26_the_saving_tests_run_twice_in_a_row_and_leave_no_schema_behind, "postgres"),
        Test(ContextSavingServerAcceptance.a35_a_deferred_violation_and_a_skipped_insert_fail_a_one_statement_save, "postgres"),
        Test(RawQuerying.Array_hole_with_nulls, "postgres"),
        Test(RawQuerying.Citext_needs_cast_uncomposed, "postgres"),
        Test(RawQuerying.Insert_returning_uncomposed, "postgres"),
        Test(SchemaCreation.Dependent_view_blocks_delete, "postgres"),
        Test(SchemaCreation.Database_mode, "postgres"),
        Test(SchemaCreation.Database_drop_refused_while_connected, "postgres"),
        Test(SchemaCreation.Long_names, "postgres"),
        Test(Readme.Schema_sample, "postgres"),
        Test(Readme.Raw_sql_sample, "postgres"),
        Test(RawSqlSchemaServerAcceptance.a1_fromsql_returns_the_matching_books_tracked_with_the_year_as_parameter_1, "postgres"),
        Test(
            RawSqlSchemaServerAcceptance.a2_fromsqlraw_and_sqlqueryraw_send_each_argument_as_a_parameter_in_placeholder_order,
            "postgres"
        ),
        Test(
            RawSqlSchemaServerAcceptance.a4_a_composed_raw_root_is_a_derived_table_and_returns_what_linq_to_objects_returns,
            "postgres"
        ),
        Test(RawSqlSchemaServerAcceptance.a5_an_uncomposed_raw_text_is_sent_as_written_and_columns_are_read_by_name, "postgres"),
        Test(
            RawSqlSchemaServerAcceptance.a6_one_text_with_other_hole_values_reuses_its_cache_entry_and_a_null_hole_is_untyped,
            "postgres"
        ),
        Test(
            RawSqlSchemaServerAcceptance.a8_sqlquery_maps_an_unregistered_class_a_keyless_type_and_a_scalar_and_never_tracks,
            "postgres"
        ),
        Test(
            RawSqlSchemaServerAcceptance.a9_a_keyless_type_reads_its_view_through_its_set_and_a_view_less_one_only_through_raw_sql,
            "postgres"
        ),
        Test(RawSqlSchemaServerAcceptance.a10_executesql_returns_the_rows_affected_and_uses_the_user_transaction, "postgres"),
        Test(
            RawSqlSchemaServerAcceptance.a11_ensurecreated_creates_every_model_table_on_an_empty_schema_and_a_second_call_runs_no_ddl,
            "postgres"
        ),
        Test(
            RawSqlSchemaServerAcceptance.a12_ensurecreated_with_only_some_tables_throws_naming_them_and_creates_nothing,
            "postgres"
        ),
        Test(RawSqlSchemaServerAcceptance.a13_ensuredeleted_drops_exactly_the_model_tables_and_never_a_schema, "postgres"),
        Test(
            RawSqlSchemaServerAcceptance.a14_a_dependent_view_the_model_does_not_own_makes_ensuredeleted_fail_with_every_table_present,
            "postgres"
        ),
        Test(
            RawSqlSchemaServerAcceptance.a15_manage_database_creates_a_missing_database_with_its_tables_and_drops_it,
            "postgres"
        ),
        Test(
            RawSqlSchemaServerAcceptance.a16_a_database_with_another_session_is_not_dropped_and_no_database_is_touched_without_manage_database,
            "postgres"
        ),
        Test(
            RawSqlSchemaServerAcceptance.a18_golden_ddl_writes_each_column_key_index_and_schema_form_as_the_design_states,
            "postgres"
        ),
        Test(
            RawSqlSchemaServerAcceptance.a19_a_long_convention_name_is_shortened_and_a_long_explicit_name_fails_before_any_statement,
            "postgres"
        ),
        Test(RawSqlSchemaServerAcceptance.a23_an_array_hole_with_null_elements_reaches_the_server_in_order, "postgres"),
        Test(
            RawSqlSchemaServerAcceptance.a24_executesqlraw_without_arguments_runs_a_script_and_with_a_hole_one_statement,
            "postgres"
        ),
        Test(RawSqlSchemaServerAcceptance.a25_executesqlraw_with_a_token_binds_the_token_and_sends_no_parameter, "postgres"),
        Test(
            RawSqlSchemaServerAcceptance.a26_a_failing_executesql_in_a_user_transaction_leaves_the_transaction_usable,
            "postgres"
        ),
        Test(
            RawSqlSchemaServerAcceptance.a27_two_concurrent_ensurecreated_calls_both_complete_one_true_and_one_false,
            "postgres"
        ),
        Test(
            RawSqlSchemaServerAcceptance.a28_an_alias_that_differs_from_a_mapped_column_only_in_case_fails_naming_the_column,
            "postgres"
        ),
        Test(
            RawSqlSchemaServerAcceptance.a31_an_uncomposed_insert_returning_whose_connection_breaks_is_sent_once_with_outcome_unknown,
            "postgres"
        ),
        Test(
            RawSqlSchemaServerAcceptance.a32_an_uncomposed_read_of_a_citext_column_fails_naming_it_and_a_composed_one_reads_it,
            "postgres"
        ),
        Test(JobStatementProbes.Jobs_statements_change_the_rows_their_predicates_name, "postgres"),
        Test(JobStatementProbes.Jobs_bounded_reads_use_their_indexes, "postgres"),
        Test(JobStatementProbes.Jobs_transactions_take_at_most_two_savepoints, "postgres"),
        Test(JobStorePurgeIsolation.Jobs_a_purge_batch_is_one_read_committed_transaction, "postgres"),
#endif
#if DATA_DRIVER_MYSQL
        Test(Behaviour.MySql.Connecting.Mysql_connecting_select_one_from_options_and_string, "mysql"),
        Test(Behaviour.MySql.Saving.Mysql_saving_failed_read_back_commits_nothing, "mysql"),
        Test(Behaviour.MySql.Saving.Mysql_saving_retried_deadlock, "mysql"),
        Test(Behaviour.MySql.Saving.Mysql_saving_sensitive_logging, "mysql"),
        Test(Behaviour.MySql.RowVersions.Mysql_row_versions_counter_bumps_and_conflicts, "mysql"),
        Test(Behaviour.MySql.RowVersions.Mysql_row_versions_raw_update_is_not_detected, "mysql"),
        Test(Behaviour.MySql.RowVersions.Mysql_row_versions_reload_in_repeatable_read, "mysql"),
        Test(Behaviour.MySql.RawDatetime.Mysql_raw_datetime_kinds, "mysql"),
        Test(Behaviour.MySql.JobStore.Mysql_job_store_golden_ddl, "mysql"),
        Test(Behaviour.MySql.JobStore.Mysql_job_store_bounded_reads_use_indexes, "mysql"),
        Test(Behaviour.MySql.JobStore.Mysql_job_store_ids_follow_collation, "mysql"),
        Test(Behaviour.MySql.JobStore.Mysql_job_store_purge_batches_are_transactions, "mysql"),
        Test(Behaviour.MySql.JobStore.Mysql_job_store_cancelled_creation_leaves_a_drop_text, "mysql"),
        Test(Behaviour.MySql.SchemaCreation.Mysql_schema_creation_create_twice_and_concurrently, "mysql"),
        Test(Behaviour.MySql.SchemaCreation.Mysql_schema_creation_two_databases_do_not_wait, "mysql"),
        Test(Behaviour.MySql.SchemaCreation.Mysql_schema_creation_managed_database_and_schemas, "mysql"),
        Test(Behaviour.MySql.SchemaCreation.Mysql_schema_creation_failed_create_cleans_up, "mysql"),
        Test(Behaviour.MySql.SchemaCreation.Mysql_schema_creation_case_insensitive_server, "mysql"),
        Test(Behaviour.MySql.Connecting.Mysql_connecting_init_connect_autocommit_is_overridden, "mysql"),
        Test(Behaviour.MySql.Executing.Mysql_executing_select_and_parameters, "mysql"),
        Test(Behaviour.MySql.Preparing.Mysql_preparing_every_statement_is_prepared, "mysql"),
        Test(Behaviour.MySql.ResetProbe.Mysql_reset_probe_driver_statements_leave_no_mark, "mysql"),
        Test(Behaviour.MySql.ResetProbe.Mysql_reset_probe_caller_changes_are_tracked, "mysql"),
        Test(Behaviour.MySql.ResetProbe.Mysql_reset_probe_reset_connection_effects, "mysql"),
        Test(Behaviour.MySql.ResetProbe.Mysql_reset_probe_transaction_tracker_strings, "mysql"),
        Test(Behaviour.MySql.ResetProbe.Mysql_reset_probe_caller_start_transaction_inside_driver_transaction, "mysql"),
        Test(Behaviour.MySql.ResetProbe.Mysql_reset_probe_sleep_forms, "mysql"),
        Test(Behaviour.MySql.ResetProbe.Mysql_reset_probe_preconditions, "mysql"),
        Test(Behaviour.MySql.Tls.Mysql_tls_default_mode_validates, "mysql"),
        Test(Behaviour.MySql.Tls.Mysql_tls_modes, "mysql"),
        Test(Behaviour.MySql.Authenticating.Mysql_authenticating_full_authentication_paths, "mysql"),
        Test(Behaviour.MySql.Authenticating.Mysql_authenticating_fast_and_native, "mysql"),
        Test(Behaviour.MySql.Values.Mysql_values_every_kind_both_protocols, "mysql"),
        Test(Behaviour.MySql.Values.Mysql_values_guid_formats_and_offsets, "mysql"),
        Test(Behaviour.MySql.Errors.Mysql_errors_server_errors, "mysql"),
        Test(Behaviour.MySql.Errors.Mysql_errors_allowlisted_messages_hold_identifiers_only, "mysql"),
        Test(Behaviour.MySql.Batches.Mysql_batches_all_or_nothing, "mysql"),
        Test(Behaviour.MySql.Scripts.Mysql_scripts_calls_and_scripts, "mysql"),
        Test(Behaviour.MySql.Scripts.Mysql_scripts_generated_keys_and_found_rows, "mysql"),
        Test(Behaviour.MySql.Transactions.Mysql_transactions_isolation_and_autocommit, "mysql"),
        Test(Behaviour.MySql.Transactions.Mysql_transactions_deadlock_and_lost, "mysql"),
        Test(Behaviour.MySql.Cancelling.Mysql_cancelling_timeout_and_token, "mysql"),
        Test(Behaviour.MySql.Cancelling.Mysql_cancelling_batch_timeouts, "mysql"),
        Test(Behaviour.MySql.Pooling.Mysql_pooling_idle_rule_cases, "mysql"),
        Test(Behaviour.MySql.Pooling.Mysql_pooling_stress, "mysql"),
        Test(Behaviour.MySql.Pooling.Mysql_pooling_rent_timeout_and_pruning, "mysql"),
        Test(Behaviour.MySql.Resetting.Mysql_resetting_next_renter_sees_defaults, "mysql"),
        Test(Behaviour.MySql.Resetting.Mysql_resetting_rent_costs, "mysql"),
        Test(Behaviour.MySql.Resetting.Mysql_resetting_documented_carry_over, "mysql"),
        Test(Behaviour.MySql.Readme.Mysql_readme_driver_sample, "mysql"),
        Test(Behaviour.MySql.Readme.Mysql_readme_provider_sample, "mysql"),
        Test(Behaviour.MySql.ProviderProbes.Mysql_provider_probes_grouping_with_having, "mysql"),
        Test(Behaviour.MySql.ProviderProbes.Mysql_provider_probes_captured_value_in_group_key, "mysql"),
        Test(Behaviour.MySql.ProviderProbes.Mysql_provider_probes_collections_and_split_include, "mysql"),
        Test(Behaviour.MySql.ProviderProbes.Mysql_provider_probes_date_parts, "mysql"),
        Test(Behaviour.MySql.ProviderProbes.Mysql_provider_probes_duplicate_names_in_derived_table, "mysql"),
        Test(Behaviour.MySql.ProviderProbes.Mysql_provider_probes_paging_forms, "mysql"),
        Test(Behaviour.MySql.ProviderProbes.Mysql_provider_probes_date_extremes, "mysql"),
        Test(Behaviour.MySql.ProviderProbes.Mysql_provider_probes_integer_division_by_zero, "mysql"),
        Test(Behaviour.MySql.ProviderProbes.Mysql_provider_probes_update_assigns_left_to_right, "mysql"),
        Test(Behaviour.MySql.ProviderProbes.Mysql_provider_probes_subquery_over_update_target, "mysql"),
        Test(Behaviour.MySql.ProviderProbes.Mysql_provider_probes_trim_by_regexp, "mysql"),
        Test(Behaviour.MySql.ProviderProbes.Mysql_provider_probes_decimal_result_scale, "mysql"),
        Test(Behaviour.MySql.ProviderProbes.Mysql_provider_probes_comparisons_without_a_column, "mysql"),
        Test(Behaviour.MySql.ProviderBasics.Mysql_provider_basics_save_find_and_query, "mysql"),
        Test(Behaviour.MySql.ProviderBasics.Mysql_provider_basics_non_strict_session_is_refused, "mysql"),
        Test(Behaviour.MySql.Collations.Mysql_collations_default_is_case_insensitive, "mysql"),
        Test(Behaviour.MySql.StoreTypes.Mysql_store_types_every_kind_round_trips, "mysql"),
#endif
#if DATA_DRIVER_SQLSERVER
        Test(Behaviour.SqlServer.ProviderBasics.Sqlserver_provider_basics_reads, "sqlserver"),
        Test(Behaviour.SqlServer.Saving.Sqlserver_saving_triggers, "sqlserver"),
        Test(Behaviour.SqlServer.Saving.Sqlserver_saving_retries, "sqlserver"),
        Test(Behaviour.SqlServer.Saving.Sqlserver_identity_values, "sqlserver"),
        Test(Behaviour.SqlServer.RowVersions.Sqlserver_row_versions, "sqlserver"),
        Test(Behaviour.SqlServer.Savepoints.Sqlserver_savepoints, "sqlserver"),
        Test(Behaviour.SqlServer.Strings.Sqlserver_strings_concatenate_whole, "sqlserver"),
        Test(Behaviour.SqlServer.Strings.Sqlserver_strings_match_as_csharp_does, "sqlserver"),
        Test(Behaviour.SqlServer.Strings.Sqlserver_strings_varchar_keys, "sqlserver"),
        Test(Behaviour.SqlServer.Strings.Sqlserver_values_language, "sqlserver"),
        Test(Behaviour.SqlServer.Querying.Sqlserver_contains_lists, "sqlserver"),
        Test(Behaviour.SqlServer.Querying.Sqlserver_set_operations, "sqlserver"),
        Test(Behaviour.SqlServer.Querying.Sqlserver_paging, "sqlserver"),
        Test(Behaviour.SqlServer.Querying.Sqlserver_values_decimals, "sqlserver"),
        Test(Behaviour.SqlServer.Querying.Sqlserver_values_mapped_types, "sqlserver"),
        Test(Behaviour.SqlServer.SchemaCreation.Sqlserver_schema_creation_store_types, "sqlserver"),
        Test(Behaviour.SqlServer.SchemaCreation.Sqlserver_schema_creation_failures, "sqlserver"),
        Test(Behaviour.SqlServer.SchemaCreation.Sqlserver_schema_creation_races, "sqlserver"),
        Test(Behaviour.SqlServer.SchemaCreation.Sqlserver_schema_creation_drops_referencing_tables, "sqlserver"),
        Test(Behaviour.SqlServer.SchemaCreation.Sqlserver_schema_creation_managed_database, "sqlserver"),
        Test(Behaviour.SqlServer.SchemaCreation.Sqlserver_schema_creation_managed_database_in_use, "sqlserver"),
        Test(Behaviour.SqlServer.JobStore.Sqlserver_job_store_golden_ddl, "sqlserver"),
        Test(Behaviour.SqlServer.JobStore.Sqlserver_job_store_bounded_reads_use_indexes, "sqlserver"),
        Test(Behaviour.SqlServer.JobStore.Sqlserver_job_store_ids_follow_collation, "sqlserver"),
        Test(Behaviour.SqlServer.JobStore.Sqlserver_job_store_purge_batches_are_transactions, "sqlserver"),
        Test(Behaviour.SqlServer.Connecting.Sqlserver_connecting_opens_from_options_and_string, "sqlserver"),
        Test(Behaviour.SqlServer.Connecting.Sqlserver_connecting_wrong_password_and_database, "sqlserver"),
        Test(Behaviour.SqlServer.Tls.Sqlserver_tls_validation, "sqlserver"),
        Test(Behaviour.SqlServer.Tls.Sqlserver_tls_strict_connects, "sqlserver"),
        Test(Behaviour.SqlServer.Tls.Sqlserver_tls_strict_not_transient, "sqlserver"),
        Test(Behaviour.SqlServer.Tls.Sqlserver_tls_server_certificate_pinning, "sqlserver"),
        Test(Behaviour.SqlServer.Executing.Sqlserver_executing_results_by_statement, "sqlserver"),
        Test(Behaviour.SqlServer.Executing.Sqlserver_executing_first_codecs, "sqlserver"),
        Test(Behaviour.SqlServer.Executing.Sqlserver_executing_select_one_from_options_and_string, "sqlserver"),
        Test(Behaviour.SqlServer.Authenticating.Sqlserver_authenticating_integrated_login, "sqlserver"),
        Test(Behaviour.SqlServer.Values.Sqlserver_values_round_trips, "sqlserver"),
        Test(Behaviour.SqlServer.Values.Sqlserver_values_rejections, "sqlserver"),
        Test(Behaviour.SqlServer.Values.Sqlserver_values_large_and_collated, "sqlserver"),
        Test(Behaviour.SqlServer.Values.Sqlserver_values_unsupported_types_skipped, "sqlserver"),
        Test(Behaviour.SqlServer.Errors.Sqlserver_errors_duplicate_key, "sqlserver"),
        Test(Behaviour.SqlServer.Transactions.Sqlserver_transactions_isolation_levels, "sqlserver"),
        Test(Behaviour.SqlServer.Transactions.Sqlserver_transactions_caller_commit_and_nesting, "sqlserver"),
        Test(Behaviour.SqlServer.Transactions.Sqlserver_transactions_deadlock_and_snapshot_conflict, "sqlserver"),
        Test(Behaviour.SqlServer.Batches.Sqlserver_batches_duplicate_key, "sqlserver"),
        Test(Behaviour.SqlServer.Batches.Sqlserver_batches_deadlock_outside_transaction, "sqlserver"),
        Test(Behaviour.SqlServer.Batches.Sqlserver_batches_results, "sqlserver"),
        Test(Behaviour.SqlServer.Batches.Sqlserver_batches_reader_disposed_early, "sqlserver"),
        Test(Behaviour.SqlServer.Batches.Sqlserver_batches_user_options, "sqlserver"),
        Test(Behaviour.SqlServer.Scripts.Sqlserver_scripts_all_or_nothing, "sqlserver"),
        Test(Behaviour.SqlServer.Scripts.Sqlserver_scripts_scopes, "sqlserver"),
        Test(Behaviour.SqlServer.Scripts.Sqlserver_scripts_parameter_limit, "sqlserver"),
        Test(Behaviour.SqlServer.Readme.Sqlserver_readme_driver_sample, "sqlserver"),
        Test(Behaviour.SqlServer.Readme.Sqlserver_readme_provider_sample, "sqlserver"),
        Test(Behaviour.SqlServer.Cancelling.Sqlserver_cancelling_waitfor, "sqlserver"),
        Test(Behaviour.SqlServer.Cancelling.Sqlserver_cancelling_batch_timeout, "sqlserver"),
        Test(Behaviour.SqlServer.Pooling.Sqlserver_pooling_session_restored, "sqlserver"),
        Test(Behaviour.SqlServer.Pooling.Sqlserver_pooling_idle_holds_session_lock, "sqlserver"),
        Test(Behaviour.SqlServer.Pooling.Sqlserver_pooling_stress, "sqlserver"),
        Test(Behaviour.SqlServer.Pooling.Sqlserver_pooling_wait_timeout_and_pruning, "sqlserver"),
#endif
    ];

    public static BehaviourTest Test(Func<DatabaseServer, CancellationToken, Task> method, params string[] providers)
    {
        ArgumentNullException.ThrowIfNull(method);
        return new BehaviourTest(method.Method.Name, method, providers);
    }

    /// <summary>A provider-neutral row (<c>Behaviour/Orm</c>): one registration that runs on every provider compiled in.</summary>
    public static BehaviourTest Neutral(Func<DatabaseServer, CancellationToken, Task> method)
    {
        ArgumentNullException.ThrowIfNull(method);
        return Test(method, NeutralProviders);
    }

    // A property, not a field: All is initialised first, in declaration order.
    private static string[] NeutralProviders =>
        [
#if DATA_DRIVER_POSTGRES
            "postgres",
#endif
#if DATA_DRIVER_MYSQL
            "mysql",
#endif
#if DATA_DRIVER_SQLSERVER
            "sqlserver",
#endif
        ];
}
