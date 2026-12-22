using Darkraise.Data;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.SqlServer;
using Darkraise.Data.Drivers.SqlServer.Protocol;
using Darkraise.Tests.Data.Drivers.SqlServer;

namespace Darkraise.Tests.Data.Saving;

public sealed class SqlServerSaveTests
{
    private const ushort More = 0x0001;
    private const ushort Count = 0x0010;
    private const ushort AttentionAck = 0x0020;
    private const ushort DeleteCommand = 0xC4;

    [Fact]
    public async Task Bulk_delete_cancelled_after_it_committed()
    {
        using var cancel = new CancellationTokenSource();
        await using SqlServerScriptedServer server = await SqlServerScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await session.AcceptLoginAsync(cancellationToken: cancellation);
                await session.ReadMessageAsync(cancellation);
                // The delete's own count, with the count statement's row still to come when the caller cancels.
                await session.SendPacketAsync(0x00, new TdsTokenBuilder().Done(More | Count, 3, DeleteCommand), cancellation);
                await cancel.CancelAsync();
                Assert.Equal(PacketType.Attention, (await session.ReadMessageAsync(cancellation)).Type);
                await session.SendPacketAsync(0x01, new TdsTokenBuilder().Done(AttentionAck, 0), cancellation);
            }
        );
        await using (
            var source = new SqlServerSource(
                new SqlServerSourceOptions
                {
                    DataSource = $"127.0.0.1,{server.Port}",
                    UserId = "user",
                    Password = "password",
                    InitialCatalog = "darkraise",
                    RootCertificate = SqlServerScriptedServer.RootPath,
                    CancellationTimeout = TimeSpan.FromSeconds(30),
                }
            )
        )
        {
            await using var context = new SavingContext(
                new DbContextOptionsBuilder<SavingContext>().UseSqlServer(source).Options
            );

            OperationCanceledException cancelled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                context.Set<Stamp>().ExecuteDeleteAsync(cancel.Token)
            );

            var stands = Assert.IsType<DatabaseConnectionException>(cancelled.InnerException);
            Assert.True(stands.OutcomeUnknown);
            Assert.Contains("its work stands", stands.Message, StringComparison.Ordinal);
        }
        await server.WhenScriptsCompleteAsync();
    }

    [Theory]
    [InlineData("FATAL", 596, true)]
    [InlineData("ERROR", 547, false)]
    public void Ended_session_is_a_broken_connection(string severity, int number, bool transient)
    {
        var error = new DatabaseServerException(
            "refused",
            "HY000",
            severity,
            null,
            isTransient: false,
            outcomeUnknown: severity == "FATAL",
            statementIndex: null,
            errorNumber: number
        );

        Assert.Equal((transient, false), SaveOutcome.Classify(SavePhase.BeforeCommit, error));
        // A lone statement may have committed before the session ended.
        Assert.Equal((false, severity == "FATAL"), SaveOutcome.Classify(SavePhase.LoneStatementWritten, error));
    }
}
