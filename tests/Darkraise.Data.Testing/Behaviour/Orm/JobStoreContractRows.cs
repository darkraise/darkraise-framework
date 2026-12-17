#if DATA_DRIVER_POSTGRES || DATA_DRIVER_MYSQL || DATA_DRIVER_SQLSERVER
using Darkraise.Data.Testing.Jobs;

namespace Darkraise.Data.Testing.Behaviour.Orm;

// The storage contract on the database job store (job storage spec §3.9, A1): one row per case of
// JobStorageContract.Cases, named Jobs_contract_ and the case's name with every character that is not a letter or a
// digit written as an underscore and a trailing underscore removed.
public static class JobStoreContractRows
{
    public static Task Jobs_contract_CreateJob_And_GetJob_RoundTrip(DatabaseServer server, CancellationToken cancellation) =>
        Run(server, "CreateJob_And_GetJob_RoundTrip", cancellation);

    public static Task Jobs_contract_GetJob_NonExistent_ReturnsNull(DatabaseServer server, CancellationToken cancellation) =>
        Run(server, "GetJob_NonExistent_ReturnsNull", cancellation);

    public static Task Jobs_contract_UpdateJob_ChangesState(DatabaseServer server, CancellationToken cancellation) =>
        Run(server, "UpdateJob_ChangesState", cancellation);

    public static Task Jobs_contract_UpdateJob_WithStaleExpectedState_IsRejected(
        DatabaseServer server,
        CancellationToken cancellation
    ) => Run(server, "UpdateJob_WithStaleExpectedState_IsRejected", cancellation);

    public static Task Jobs_contract_DeleteJob_RemovesJob(DatabaseServer server, CancellationToken cancellation) =>
        Run(server, "DeleteJob_RemovesJob", cancellation);

    public static Task Jobs_contract_GetJobsByState_FiltersCorrectly(DatabaseServer server, CancellationToken cancellation) =>
        Run(server, "GetJobsByState_FiltersCorrectly", cancellation);

    public static Task Jobs_contract_FetchNextJob_ClaimsJob(DatabaseServer server, CancellationToken cancellation) =>
        Run(server, "FetchNextJob_ClaimsJob", cancellation);

    public static Task Jobs_contract_FetchNextJob_NoJobs_ReturnsNull(DatabaseServer server, CancellationToken cancellation) =>
        Run(server, "FetchNextJob_NoJobs_ReturnsNull", cancellation);

    public static Task Jobs_contract_FetchNextJob_AlreadyProcessing_SkipsIt(
        DatabaseServer server,
        CancellationToken cancellation
    ) => Run(server, "FetchNextJob_AlreadyProcessing_SkipsIt", cancellation);

    public static Task Jobs_contract_GetDueScheduledJobs_ReturnsDueJobs(DatabaseServer server, CancellationToken cancellation) =>
        Run(server, "GetDueScheduledJobs_ReturnsDueJobs", cancellation);

    public static Task Jobs_contract_GetJobsReadyForRetry_ReturnsReadyJobs(
        DatabaseServer server,
        CancellationToken cancellation
    ) => Run(server, "GetJobsReadyForRetry_ReturnsReadyJobs", cancellation);

    public static Task Jobs_contract_GetContinuations_ReturnsContinuations(
        DatabaseServer server,
        CancellationToken cancellation
    ) => Run(server, "GetContinuations_ReturnsContinuations", cancellation);

    public static Task Jobs_contract_GetStatistics_ReturnsCorrectCounts(DatabaseServer server, CancellationToken cancellation) =>
        Run(server, "GetStatistics_ReturnsCorrectCounts", cancellation);

    public static Task Jobs_contract_GetStatisticsAsync_CountsCancelledJobs(
        DatabaseServer server,
        CancellationToken cancellation
    ) => Run(server, "GetStatisticsAsync_CountsCancelledJobs", cancellation);

    public static Task Jobs_contract_UpsertRecurringJob_And_GetRecurringJob_RoundTrip(
        DatabaseServer server,
        CancellationToken cancellation
    ) => Run(server, "UpsertRecurringJob_And_GetRecurringJob_RoundTrip", cancellation);

    public static Task Jobs_contract_GetAllRecurringJobs_ReturnsAll(DatabaseServer server, CancellationToken cancellation) =>
        Run(server, "GetAllRecurringJobs_ReturnsAll", cancellation);

    public static Task Jobs_contract_DeleteRecurringJob_RemovesIt(DatabaseServer server, CancellationToken cancellation) =>
        Run(server, "DeleteRecurringJob_RemovesIt", cancellation);

    public static Task Jobs_contract_AddHistoryEntry_And_GetHistory_RoundTrip(
        DatabaseServer server,
        CancellationToken cancellation
    ) => Run(server, "AddHistoryEntry_And_GetHistory_RoundTrip", cancellation);

    public static Task Jobs_contract_PurgeJobs_RemovesOldCompletedJobs(DatabaseServer server, CancellationToken cancellation) =>
        Run(server, "PurgeJobs_RemovesOldCompletedJobs", cancellation);

    public static Task Jobs_contract_PurgeJobs_RemovesDeletedJobs(DatabaseServer server, CancellationToken cancellation) =>
        Run(server, "PurgeJobs_RemovesDeletedJobs", cancellation);

    public static Task Jobs_contract_PurgeJobsAsync_PurgesCancelledJobsOnTheCompletedSchedule(
        DatabaseServer server,
        CancellationToken cancellation
    ) => Run(server, "PurgeJobsAsync_PurgesCancelledJobsOnTheCompletedSchedule", cancellation);

    public static Task Jobs_contract_Fetch_sets_a_new_claim_and_heartbeat(
        DatabaseServer server,
        CancellationToken cancellation
    ) => Run(server, "Fetch_sets_a_new_claim_and_heartbeat", cancellation);

    public static Task Jobs_contract_An_update_under_a_stale_claim_is_refused(
        DatabaseServer server,
        CancellationToken cancellation
    ) => Run(server, "An_update_under_a_stale_claim_is_refused", cancellation);

    public static Task Jobs_contract_An_update_out_of_Processing_clears_the_claim(
        DatabaseServer server,
        CancellationToken cancellation
    ) => Run(server, "An_update_out_of_Processing_clears_the_claim", cancellation);

    public static Task Jobs_contract_An_update_that_stays_Processing_keeps_the_later_heartbeat(
        DatabaseServer server,
        CancellationToken cancellation
    ) => Run(server, "An_update_that_stays_Processing_keeps_the_later_heartbeat", cancellation);

    public static Task Jobs_contract_Renew_writes_only_the_heartbeat(DatabaseServer server, CancellationToken cancellation) =>
        Run(server, "Renew_writes_only_the_heartbeat", cancellation);

    public static Task Jobs_contract_Renew_returns_false_once_the_claim_is_gone_requeued(
        DatabaseServer server,
        CancellationToken cancellation
    ) => Run(server, "Renew_returns_false_once_the_claim_is_gone(requeued)", cancellation);

    public static Task Jobs_contract_Renew_returns_false_once_the_claim_is_gone_requeued_and_fetched_again(
        DatabaseServer server,
        CancellationToken cancellation
    ) => Run(server, "Renew_returns_false_once_the_claim_is_gone(requeued and fetched again)", cancellation);

    public static Task Jobs_contract_Renew_returns_false_once_the_claim_is_gone_deleted(
        DatabaseServer server,
        CancellationToken cancellation
    ) => Run(server, "Renew_returns_false_once_the_claim_is_gone(deleted)", cancellation);

    public static Task Jobs_contract_Renew_returns_false_once_the_claim_is_gone_updated_to_Deleted(
        DatabaseServer server,
        CancellationToken cancellation
    ) => Run(server, "Renew_returns_false_once_the_claim_is_gone(updated to Deleted)", cancellation);

    public static Task Jobs_contract_Requeue_takes_jobs_at_or_before_the_threshold(
        DatabaseServer server,
        CancellationToken cancellation
    ) => Run(server, "Requeue_takes_jobs_at_or_before_the_threshold", cancellation);

    public static Task Jobs_contract_A_renewal_racing_a_requeue_ends_in_one_of_two_states(
        DatabaseServer server,
        CancellationToken cancellation
    ) => Run(server, "A_renewal_racing_a_requeue_ends_in_one_of_two_states", cancellation);

    public static Task Jobs_contract_TryAdvance_is_refused_when_the_record_moved_or_is_gone_moved(
        DatabaseServer server,
        CancellationToken cancellation
    ) => Run(server, "TryAdvance_is_refused_when_the_record_moved_or_is_gone(moved)", cancellation);

    public static Task Jobs_contract_TryAdvance_is_refused_when_the_record_moved_or_is_gone_gone(
        DatabaseServer server,
        CancellationToken cancellation
    ) => Run(server, "TryAdvance_is_refused_when_the_record_moved_or_is_gone(gone)", cancellation);

    private static async Task Run(DatabaseServer server, string name, CancellationToken cancellation)
    {
        await using JobStoreScope scope = await JobStoreScope.CreateAsync(server, cancellation).ConfigureAwait(false);
        var harness = new JobStoreHarness(
            scope.Store,
            () => scope.NewStore(),
            () => scope.Clock.GetUtcNow().UtcDateTime,
            scope.Clock.Advance,
            TimeSpan.FromMicroseconds(1)
        );
        await JobStorageContract
            .Cases.Single(contractCase => contractCase.Name == name)
            .Run(harness, cancellation)
            .ConfigureAwait(false);
    }
}
#endif
