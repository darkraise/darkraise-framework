using System.Reflection;
using X = Xunit.Assert;

namespace Darkraise.Tests.Testing.Authoring;

public sealed class AuthoringTests
{
    [Fact]
    public void Theory_data_yields_its_rows_in_order()
    {
        var data = new Darkraise.Testing.TheoryData<int, string> { { 1, "a" }, { 2, null! } };
        data.Add(3, "c");

        X.Equal(
            [
                [1, "a"],
                [2, null],
                [3, "c"],
            ],
            ((IEnumerable<object?[]>)data).ToArray()
        );
    }

    [Fact]
    public void Theory_data_exists_for_one_to_eight_columns()
    {
        IEnumerable<object?[]>[] data =
        [
            new Darkraise.Testing.TheoryData<int> { 1 },
            new Darkraise.Testing.TheoryData<int, int> { { 1, 2 } },
            new Darkraise.Testing.TheoryData<int, int, int> { { 1, 2, 3 } },
            new Darkraise.Testing.TheoryData<int, int, int, int> { { 1, 2, 3, 4 } },
            new Darkraise.Testing.TheoryData<int, int, int, int, int> { { 1, 2, 3, 4, 5 } },
            new Darkraise.Testing.TheoryData<int, int, int, int, int, int> { { 1, 2, 3, 4, 5, 6 } },
            new Darkraise.Testing.TheoryData<int, int, int, int, int, int, int> { { 1, 2, 3, 4, 5, 6, 7 } },
            new Darkraise.Testing.TheoryData<int, int, int, int, int, int, int, int> { { 1, 2, 3, 4, 5, 6, 7, 8 } },
        ];

        for (int arity = 1; arity <= data.Length; arity++)
        {
            object?[] row = X.Single(data[arity - 1]);
            X.Equal(Enumerable.Range(1, arity).Cast<object?>(), row);
        }
    }

    [Fact]
    public void Theory_data_of_one_column_takes_a_collection_expression()
    {
        Darkraise.Testing.TheoryData<string> data = [.. new[] { "a", "b" }];

        X.Equal(
            [
                ["a"],
                ["b"],
            ],
            ((IEnumerable<object?[]>)data).ToArray()
        );
    }

    [Fact]
    public void A_fact_subclass_can_set_its_members()
    {
        var fact = new Darkraise.Testing.FactAttribute();

        X.Equal("r", new SkippedFact().Skip);
        X.Equal("t", new NamedTheory().DisplayName);
        X.Null(fact.Skip);
        X.Null(fact.DisplayName);
        X.Equal(0, fact.Timeout);
        X.IsAssignableFrom<Darkraise.Testing.FactAttribute>(new Darkraise.Testing.TheoryAttribute());
    }

    [Fact]
    public void Attribute_usage_allows_what_tests_write()
    {
        X.True(Usage<Darkraise.Testing.InlineDataAttribute>().AllowMultiple);
        X.True(Usage<Darkraise.Testing.MemberDataAttribute>().AllowMultiple);
        X.True(Usage<Darkraise.Testing.TraitAttribute>().AllowMultiple);
        X.True(Usage<Darkraise.Testing.TraitAttribute>().ValidOn.HasFlag(AttributeTargets.Class));
        X.True(Usage<Darkraise.Testing.TraitAttribute>().ValidOn.HasFlag(AttributeTargets.Method));
        X.True(Usage<Darkraise.Testing.CollectionAttribute>().ValidOn.HasFlag(AttributeTargets.Class));
        X.True(Usage<Darkraise.Testing.CollectionDefinitionAttribute>().ValidOn.HasFlag(AttributeTargets.Class));
        X.Equal(AttributeTargets.Method, Usage<Darkraise.Testing.FactAttribute>().ValidOn);
        X.False(Usage<Darkraise.Testing.FactAttribute>().AllowMultiple);
    }

    [Fact]
    public void A_collection_definition_carries_its_flag()
    {
        var definition = new Darkraise.Testing.CollectionDefinitionAttribute("X") { DisableParallelization = true };
        var member = new Darkraise.Testing.MemberDataAttribute("M") { MemberType = typeof(string) };

        X.Equal("X", definition.Name);
        X.True(definition.DisableParallelization);
        X.Equal("M", member.MemberName);
        X.Equal(typeof(string), member.MemberType);
    }

    [Fact]
    public void Constructor_arguments_are_exposed()
    {
        X.Equal([1, "a"], new Darkraise.Testing.InlineDataAttribute(1, "a").Data);
        X.Equal([null], new Darkraise.Testing.InlineDataAttribute(null).Data);
        X.Equal("C", new Darkraise.Testing.CollectionAttribute("C").Name);

        var trait = new Darkraise.Testing.TraitAttribute("Category", "Corpus");
        X.Equal(("Category", "Corpus"), (trait.Name, trait.Value));
        X.Equal([new KeyValuePair<string, string>("Category", "Corpus")], ((Darkraise.Testing.ITraitAttribute)trait).GetTraits());
    }

    private static AttributeUsageAttribute Usage<T>()
        where T : Attribute => typeof(T).GetCustomAttribute<AttributeUsageAttribute>()!;

    private sealed class SkippedFact : Darkraise.Testing.FactAttribute
    {
        public SkippedFact() => Skip = "r";
    }

    private sealed class NamedTheory : Darkraise.Testing.TheoryAttribute
    {
        public NamedTheory() => DisplayName = "t";
    }
}
