using Darkraise.Data.Testing.Jobs;
using Darkraise.Jobs.Storage;

namespace Darkraise.Tests.Data.Jobs;

public sealed class FileStoreContractTests
{
    public static TheoryData<string> Cases => [.. JobStorageContract.Cases.Select(contractCase => contractCase.Name)];

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task A_contract_case_holds_for_the_file_store(string name)
    {
        string directory = Path.Combine(Path.GetTempPath(), "darkraise_contract_" + Guid.NewGuid().ToString("N")[..8]);
        ManualClock clock = new();
        List<FileJobStorage> stores = [];
        FileJobStorage Open()
        {
            var store = new FileJobStorage(new FileStorageOptions { Directory = directory }, null, clock);
            stores.Add(store);
            return store;
        }

        try
        {
            var harness = new JobStoreHarness(
                Open(),
                Open,
                () => clock.GetUtcNow().UtcDateTime,
                clock.Advance,
                TimeSpan.FromTicks(1)
            );

            await JobStorageContract
                .Cases.Single(contractCase => contractCase.Name == name)
                .Run(harness, TestContext.Current.CancellationToken);
        }
        finally
        {
            foreach (FileJobStorage store in stores)
                store.Dispose();
            try
            {
                Directory.Delete(directory, true);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
