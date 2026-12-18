using Darkraise.Data.Drivers;
using Darkraise.Data.Testing.Model;

namespace Darkraise.Tests.Data.Saving.Fakes;

/// <summary>One statement sent as one round trip.</summary>
public sealed class ScriptedCommand : DatabaseCommand
{
    private readonly ScriptedConnection connection;
    private readonly ScriptedStatement statement;

    internal ScriptedCommand(ScriptedConnection connection, string sql)
    {
        this.connection = connection;
        statement = new ScriptedStatement(sql, new RecordingParameterWriter());
    }

    public override ParameterWriter Parameters => statement.Parameters;

    internal override void MayCommitUnseen() => connection.Source.RecordUnseen(statement.Sql);

    public override ValueTask<long> ExecuteAsync(CancellationToken cancellationToken = default) =>
        connection.ExecuteAsync([statement], cancellationToken);

    public override ValueTask<RowReader> ExecuteReaderAsync(CancellationToken cancellationToken = default) =>
        connection.ExecuteReaderAsync([statement], cancellationToken);
}
