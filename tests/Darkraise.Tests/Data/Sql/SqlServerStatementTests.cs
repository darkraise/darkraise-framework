using Darkraise.Data;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Darkraise.Data.Providers.SqlServer;
using Darkraise.Data.Query;
using Darkraise.Data.Sql;

namespace Darkraise.Tests.Data.Sql;

public sealed class SqlServerStatementTests
{
    private static readonly SqlServerSqlDialect Dialect = SqlServerSqlDialect.Instance;
    private static readonly SqlTable Table = new("dbo", "Rows");
    private static readonly SqlColumn Id = new("Id", "int", ScalarKind.Int32);
    private static readonly SqlColumn Age = new("Age", "int", ScalarKind.Int32);
    private static readonly SqlColumn Version = new("Version", "rowversion", ScalarKind.Bytes);
    private static readonly SqlColumn Rate = new("Rate", "float", ScalarKind.Decimal);
    private static readonly SqlColumn Code = new("Code", "varchar(20)", ScalarKind.String)
    {
        Collation = "Cyrillic_General_CI_AS",
    };

    [Fact]
    public void Names()
    {
        Assert.Equal("[a]]b]", Dialect.Quote("a]b"));
        Assert.Equal("@p0", Dialect.Placeholder(1));
        Assert.Equal("COLLATE Latin1_General_100_BIN2", Dialect.Collate("Latin1_General_100_BIN2"));
        Assert.Throws<ArgumentException>(() => Dialect.Collate("a; DROP TABLE b"));
    }

    [Fact]
    public void Saves()
    {
        Assert.Equal(
            "INSERT INTO [dbo].[Rows] ([Age]) OUTPUT INSERTED.[Id], CAST(INSERTED.[Rate] AS decimal(38,18)) AS [Rate] VALUES (@p0)",
            Dialect.Generate(new InsertStatement(Table, [Age], [Id, Rate]))
        );
        Assert.Equal(
            "INSERT INTO [dbo].[Rows] OUTPUT INSERTED.[Id] DEFAULT VALUES",
            Dialect.Generate(new InsertStatement(Table, [], [Id]))
        );
        Assert.Equal(
            "IF COLUMNPROPERTY(OBJECT_ID(N'[dbo].[Rows]'), N'Id', 'IsIdentity') = 1 SET IDENTITY_INSERT [dbo].[Rows] ON; "
                + "INSERT INTO [dbo].[Rows] ([Id], [Age]) VALUES (@p0, @p1); "
                + "SELECT ROWCOUNT_BIG()",
            Dialect.Generate(new InsertStatement(Table, [Id, Age], []) { WrittenIdentity = "Id" })
        );
        Assert.Equal(
            "UPDATE [dbo].[Rows] SET [Age] = @p0 OUTPUT INSERTED.[Version] WHERE [Id] = @p1 AND [Version] = @p2",
            Dialect.Generate(new UpdateStatement(Table, [Age], [Id], [Version]) { Tokens = [new(Version, false)] })
        );
        Assert.Equal(
            "UPDATE [dbo].[Rows] SET [Age] = @p0 WHERE [Id] = @p1 AND [Age] IS NOT DISTINCT FROM @p2; SELECT ROWCOUNT_BIG()",
            Dialect.Generate(new UpdateStatement(Table, [Age], [Id], []) { Tokens = [new(Age, true)] })
        );
        Assert.Equal(
            "DELETE FROM [dbo].[Rows] WHERE [Code] = CAST(@p0 COLLATE Cyrillic_General_CI_AS AS varchar(8000)) "
                + "AND [Code] = @p0; SELECT ROWCOUNT_BIG()",
            Dialect.Generate(new DeleteStatement(Table, [Code]))
        );
        Assert.Equal(
            "SELECT [Id], CAST([Rate] AS decimal(38,18)) AS [Rate] FROM [dbo].[Rows] WHERE [Id] = @p0",
            Dialect.Generate(new SelectByKeyStatement(Table, [Id, Rate], [Id]))
        );
    }

    [Fact]
    public void Saves_past_triggers()
    {
        Assert.Equal(
            "DECLARE @keys TABLE ([Id] int); INSERT INTO [dbo].[Rows] ([Age]) OUTPUT INSERTED.[Id] INTO @keys VALUES (@p0); "
                + "SELECT [t].[Id], [t].[Version] FROM [dbo].[Rows] AS [t] INNER JOIN @keys AS [k] ON [t].[Id] = [k].[Id]",
            Dialect.Generate(new InsertStatement(Table, [Age], [Id, Version]) { Key = [Id], HasTriggers = true })
        );
        Assert.Equal(
            "INSERT INTO [dbo].[Rows] ([Age], [Code]) VALUES (@p0, @p1); SELECT [t].[Version] FROM [dbo].[Rows] AS [t] "
                + "WHERE @@ROWCOUNT = 1 AND [t].[Code] = CAST(@p1 COLLATE Cyrillic_General_CI_AS AS varchar(8000)) "
                + "AND [t].[Code] = @p1",
            Dialect.Generate(new InsertStatement(Table, [Age, Code], [Version]) { Key = [Code], HasTriggers = true })
        );
        Assert.Equal(
            "DECLARE @keys TABLE ([Id] int); INSERT INTO [dbo].[Rows] ([Age]) OUTPUT INSERTED.[Id] INTO @keys VALUES (@p0); "
                + "SELECT [t].[Id] FROM [dbo].[Rows] AS [t] INNER JOIN @keys AS [k] ON [t].[Id] = [k].[Id] WHERE [t].[Age] = @p0",
            Dialect.Generate(new InsertStatement(Table, [Age], [Id]) { Key = [Age, Id], HasTriggers = true })
        );
        Assert.Equal(
            "UPDATE [dbo].[Rows] SET [Age] = @p0 WHERE [Id] = @p1 AND [Version] = @p2; SELECT [t].[Version] "
                + "FROM [dbo].[Rows] AS [t] WHERE @@ROWCOUNT = 1 AND [t].[Id] = @p1",
            Dialect.Generate(
                new UpdateStatement(Table, [Age], [Id], [Version]) { Tokens = [new(Version, false)], HasTriggers = true }
            )
        );
        // Nothing to read back: the trigger changes neither the text nor the count it returns.
        Assert.Equal(
            "INSERT INTO [dbo].[Rows] ([Age]) VALUES (@p0); SELECT ROWCOUNT_BIG()",
            Dialect.Generate(new InsertStatement(Table, [Age], []) { Key = [Id], HasTriggers = true })
        );
    }

    [Fact]
    public void Bulk_statements()
    {
        var age = new SqlColumnRef("a", "Age", ScalarKind.Int32, "int", false);
        var value = new SqlParameter(new ParameterKey(0, 0), ScalarKind.Int32, "int", false);
        var where = new SqlBinary(SqlOperator.Greater, age, value, ScalarKind.Boolean, "bit", false);
        SqlSetter[] setters = [new(Age, value, "Row.Age")];
        var source = new SelectExpression(
            new SqlTableSource(Table, "b"),
            null,
            [new(new SqlColumnRef("b", "Age", ScalarKind.Int32, "int", false), false)],
            new SqlLiteral(SqlLiteralKind.One),
            null,
            false,
            [new(new SqlColumnRef("b", "Id", ScalarKind.Int32, "int", false), "c0")]
        );
        const string keyed =
            " FROM [dbo].[Rows] AS [a] INNER JOIN (SELECT TOP(1) [b].[Id] AS [c0] FROM [dbo].[Rows] AS [b] "
            + "ORDER BY [b].[Age]) AS [k] ON [a].[Id] = [k].[c0]; SELECT ROWCOUNT_BIG()";

        Assert.Equal(
            "UPDATE [a] SET [Age] = @p0 FROM [dbo].[Rows] AS [a] WHERE [a].[Age] > @p0; SELECT ROWCOUNT_BIG()",
            Dialect.Generate(new UpdateExpression(Table, "a", setters) { Predicate = where }).Sql
        );
        Assert.Equal(
            "DELETE [a] FROM [dbo].[Rows] AS [a] WHERE [a].[Age] > @p0; SELECT ROWCOUNT_BIG()",
            Dialect.Generate(new DeleteExpression(Table, "a") { Predicate = where }).Sql
        );
        Assert.Equal(
            "UPDATE [a] SET [Age] = @p0" + keyed,
            Dialect
                .Generate(
                    new UpdateExpression(Table, "a", setters)
                    {
                        Source = source,
                        SourceAlias = "k",
                        Keys = [new(Id, "c0")],
                    }
                )
                .Sql
        );
        Assert.Equal(
            "DELETE [a]" + keyed,
            Dialect
                .Generate(
                    new DeleteExpression(Table, "a")
                    {
                        Source = source,
                        SourceAlias = "k",
                        Keys = [new(Id, "c0")],
                    }
                )
                .Sql
        );
    }

    [Fact]
    public void Savepoints()
    {
        Assert.Equal("SAVE TRANSACTION [s]", Dialect.CreateSavepoint("[s]"));
        Assert.Equal("ROLLBACK TRANSACTION [s]; SAVE TRANSACTION [s]", Dialect.RollbackToSavepoint("[s]"));
        Assert.False(Dialect.ReleasesSavepoints);
        Assert.Throws<NotSupportedException>(() => Dialect.ReleaseSavepoint("[s]"));
    }

    [Fact]
    public void Ddl()
    {
        using var context = new SqlServerDdlContext(SqlServerOffline.Options<SqlServerDdlContext>());
        string[] ddl =
        [
            .. SchemaOperations.Create(context.GetModel(), context.Options.Provider!.Mapping).Select(Dialect.Generate),
        ];

        Assert.Equal(
            [
                "IF SCHEMA_ID(N'it''s') IS NULL EXEC(N'CREATE SCHEMA [it''s]')",
                "CREATE TABLE [it's].[Children] ([Id] int NOT NULL IDENTITY(1,1), "
                    + "[Code] varchar(20) COLLATE Latin1_General_100_BIN2 NOT NULL, [Count] bigint NOT NULL DEFAULT (0), "
                    + "[Made] datetime2(7) NOT NULL DEFAULT (SYSUTCDATETIME()), [Nick] nvarchar(450), [ParentId] int, "
                    + "CONSTRAINT [PK_Children] PRIMARY KEY ([Id]))",
                "CREATE TABLE [it's].[Parents] ([Id] int NOT NULL IDENTITY(1,1), [Stamp] rowversion NOT NULL, "
                    + "CONSTRAINT [PK_Parents] PRIMARY KEY ([Id]))",
                "CREATE UNIQUE INDEX [IX_Children_Code] ON [it's].[Children] ([Code])",
                "CREATE UNIQUE INDEX [IX_Children_Nick] ON [it's].[Children] ([Nick]) WHERE [Nick] IS NOT NULL",
                "CREATE INDEX [IX_Children_ParentId] ON [it's].[Children] ([ParentId])",
                "ALTER TABLE [it's].[Children] ADD CONSTRAINT [FK_Children_Parents_ParentId] FOREIGN KEY ([ParentId]) "
                    + "REFERENCES [it's].[Parents] ([Id])",
            ],
            ddl
        );
        Assert.Equal(
            "IF OBJECT_ID(N'[it''s].[Children]', N'U') IS NOT NULL ALTER TABLE [it's].[Children] DROP CONSTRAINT IF EXISTS "
                + "[FK_Children_Parents_ParentId]; DROP TABLE IF EXISTS [it's].[Children], [it's].[Parents]",
            Dialect.Generate(SchemaOperations.Drop(context.GetModel()))
        );
        Assert.Equal(
            "CREATE DATABASE [a]]b]; IF @@ERROR = 0 ALTER DATABASE [a]]b] SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE",
            Dialect.Generate(new CreateDatabaseOperation("a]b"))
        );
        Assert.Equal("DROP DATABASE [a]]b]", Dialect.Generate(new DropDatabaseOperation("a]b")));
        Assert.True(context.GetModel().EntityTypes.Single(type => type.ClrType == typeof(SqlServerParent)).HasTriggers);
        Assert.False(context.GetModel().EntityTypes.Single(type => type.ClrType == typeof(SqlServerChild)).HasTriggers);
    }
}

public sealed class SqlServerParent
{
    public int Id { get; set; }

    public byte[] Stamp { get; set; } = [];
}

public sealed class SqlServerChild
{
    public int Id { get; set; }

    public string Code { get; set; } = "";

    public string? Nick { get; set; }

    public DateTime Made { get; set; }

    public uint Count { get; set; }

    public int? ParentId { get; set; }
}

public sealed class SqlServerDdlContext(DbContextOptions options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<SqlServerParent>(parent =>
        {
            parent.ToTable("Parents", "it's", table => table.HasTrigger("stamp"));
            parent.Property(p => p.Stamp).IsRowVersion();
        });
        modelBuilder.Entity<SqlServerChild>(child =>
        {
            child.ToTable("Children", "it's");
            child.Property(c => c.Code).HasColumnType("varchar(20)").UseCollation("Latin1_General_100_BIN2");
            child.Property(c => c.Made).HasDefaultValueSql("SYSUTCDATETIME()");
            child.Property(c => c.Count).IsRowVersion();
            child.HasIndex(c => c.Code).IsUnique();
            child.HasIndex(c => c.Nick).IsUnique();
            child.HasOne<SqlServerParent>().WithMany().HasForeignKey(c => c.ParentId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
