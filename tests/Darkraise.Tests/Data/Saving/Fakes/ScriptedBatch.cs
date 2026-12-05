using Darkraise.Data.Drivers;
using Darkraise.Data.Testing.Model;

namespace Darkraise.Tests.Data.Saving.Fakes;

/// <summary>Several statements sent as one round trip.</summary>
public sealed class ScriptedBatch : DatabaseBatch
{
    private readonly ScriptedConnection connection;
    private readonly List<ScriptedStatement> statements = [];

    internal ScriptedBatch(ScriptedConnection connection) => this.connection = connection;

    public override ParameterWriter Add(string sql)
    {
        ArgumentNullException.ThrowIfNull(sql);
        var parameters = new RecordingParameterWriter();
        statements.Add(new ScriptedStatement(sql, parameters));
        return parameters;
    }

    public override ValueTask<long> ExecuteAsync(CancellationToken cancellationToken = default) =>
        connection.ExecuteAsync(Statements(), cancellationToken);

    public override ValueTask<RowReader> ExecuteReaderAsync(CancellationToken cancellationToken = default) =>
        connection.ExecuteReaderAsync(Statements(), cancellationToken);

    private ScriptedStatement[] Statements() =>
        statements.Count > 0 ? [.. statements] : throw new InvalidOperationException("The batch holds no statement.");
}
