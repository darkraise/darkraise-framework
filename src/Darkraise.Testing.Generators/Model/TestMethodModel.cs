namespace Darkraise.Testing.Generators.Model;

internal enum ReturnKind
{
    Void,
    Task,
    ValueTask,
}

// Name is escaped with @ when it is a keyword. Attribute is the creation expression of the test attribute, which
// the registry asks for Skip, DisplayName and Timeout when it is built; Traits holds the creation expressions of the
// method's ITraitAttribute attributes. A theory's rows come from Sources in declaration order; ParameterTypes are
// the parameters as generated code names them; Source is where the method is declared, named for the concrete class.
internal sealed record TestMethodModel(
    string Name,
    string DeclaringType,
    string Id,
    bool IsStatic,
    ReturnKind Return,
    string Attribute,
    bool Plain,
    EquatableArray<string> Resources,
    EquatableArray<string> Traits,
    bool IsTheory,
    EquatableArray<string> ParameterTypes,
    EquatableArray<DataSourceModel> Sources,
    SourceModel Source
);

// An [InlineData] row holds its arguments' expressions; a [MemberData] source holds the expression that reads the
// member and the member's name for the failure message.
internal sealed record DataSourceModel(
    EquatableArray<string> Arguments,
    string? Member,
    string? MemberLabel,
    bool Metadata = false,
    bool SnapshotTaken = false,
    EquatableArray<string> ColumnTypes = default
);
