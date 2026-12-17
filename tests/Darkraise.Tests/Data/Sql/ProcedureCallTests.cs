using Darkraise.Data.Providers.MySql;
using Darkraise.Data.Providers.Postgres;
using Darkraise.Data.Providers.SqlServer;

namespace Darkraise.Tests.Data.Sql;

public sealed class ProcedureCallTests
{
    [Theory]
    [InlineData("CALL p()", true, true)]
    [InlineData("\t\r\n call p($1)", true, true)]
    [InlineData("CALL\"s\".p()", true, true)]
    [InlineData("CALL`s`.p()", true, true)]
    [InlineData("Call", true, true)]
    [InlineData("/* a */ -- b\n/**/CALL p()", true, true)]
    [InlineData("-- a\rCALL p()", true, true)]
    [InlineData("CALLS p()", false, false)]
    [InlineData("CALL_p()", false, false)]
    [InlineData("call1", false, false)]
    [InlineData("CAL", false, false)]
    [InlineData("", false, false)]
    [InlineData("-- CALL p()", false, false)]
    [InlineData("/* CALL p()", false, false)]
    [InlineData("SELECT 1; CALL p()", false, false)]
    [InlineData("UPDATE a SET b = 'CALL'", false, false)]
    // PostgreSQL's DO runs a block that may commit; MySQL's evaluates expressions. DO$$ is one identifier.
    [InlineData("DO $$ BEGIN COMMIT; END $$", true, false)]
    [InlineData("/* a */ do LANGUAGE plpgsql $$ BEGIN END $$", true, false)]
    [InlineData("DO 'BEGIN END'", true, false)]
    [InlineData("DO$$ BEGIN END $$", false, false)]
    [InlineData("DOMAIN", false, false)]
    [InlineData("DO SLEEP(1)", true, false)]
    // PostgreSQL's block comments nest; MySQL's end at the first */.
    [InlineData("/* a /* b */ CALL */ CALL p()", true, true)]
    [InlineData("/* a /* b */ c */ CALL p()", true, false)]
    [InlineData("/* a /* b */ CALL p()", false, true)]
    // MySQL's -- needs white space behind it, # starts a comment, and /*! ... */ runs.
    [InlineData("--a\nCALL p()", true, false)]
    [InlineData("# a\nCALL p()", false, true)]
    [InlineData("/*!80000 CALL p() */", false, true)]
    [InlineData("/*!CALL p() */", false, true)]
    public void Only_leading_procedural_code_may_commit_in_parts(string sql, bool postgres, bool mySql)
    {
        Assert.Equal(postgres, PostgresSqlDialect.Instance.RawTextMayCommitInParts(sql));
        Assert.Equal(mySql, MySqlSqlDialect.Instance.RawTextMayCommitInParts(sql));
        Assert.True(SqlServerSqlDialect.Instance.RawTextMayCommitInParts(sql));
    }
}
