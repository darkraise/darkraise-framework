using System.Text.Json;
using System.Text.Json.Serialization;
using Darkraise.Serialization;

namespace Darkraise.Tests.Serialization;

public sealed class Unlisted
{
    public string? Name { get; set; }
}

public sealed class Listed
{
    public int Value { get; set; }
}

public enum Shade
{
    Red,
    Blue,
}

[JsonSerializable(typeof(Listed))]
internal sealed partial class ListedContext : JsonSerializerContext;

[JsonSerializable(typeof(Shade))]
internal sealed partial class ShadeContext : JsonSerializerContext;

[JsonSourceGenerationOptions(UseStringEnumConverter = true)]
[JsonSerializable(typeof(Shade))]
internal sealed partial class ShadeNamesContext : JsonSerializerContext;

public sealed class JsonResolutionTests
{
    [Fact]
    public void Reflection_without_resolver_round_trips_an_unlisted_type()
    {
        var options = JsonResolution.Create(new JsonSerializerOptions(), null, false, reflectionEnabled: true);

        var json = JsonSerializer.Serialize(new Unlisted { Name = "a" }, JsonResolution.For<Unlisted>(options));
        var back = JsonSerializer.Deserialize(json, JsonResolution.For<Unlisted>(options));

        Assert.Equal("{\"Name\":\"a\"}", json);
        Assert.Equal("a", back!.Name);
    }

    [Fact]
    public void No_reflection_fails_for_an_unlisted_type_at_the_call()
    {
        var options = JsonResolution.Create(new JsonSerializerOptions(), null, false, reflectionEnabled: false);

        Assert.True(options.IsReadOnly);
        var ex = Assert.Throws<NotSupportedException>(() => JsonResolution.For<Unlisted>(options));
        Assert.Contains("Unlisted", ex.Message);
    }

    [Fact]
    public void Resolver_comes_first()
    {
        var recorder = new RecordingResolver(ListedContext.Default);
        var options = JsonResolution.Create(new JsonSerializerOptions(), recorder, false, reflectionEnabled: true);

        Assert.NotNull(JsonResolution.For<Listed>(options));
        Assert.Contains(typeof(Listed), recorder.Requested);

        Assert.NotNull(JsonResolution.For<Unlisted>(options));
        Assert.Contains(typeof(Unlisted), recorder.Requested);
    }

    [Fact]
    public void Create_is_cached_per_template_resolver_and_flags()
    {
        var t = new JsonSerializerOptions();

        var first = JsonResolution.Create(t, ListedContext.Default, false, true);

        Assert.Same(first, JsonResolution.Create(t, ListedContext.Default, false, true));
        Assert.NotSame(first, JsonResolution.Create(t, ListedContext.Default, true, true));
        Assert.NotSame(first, JsonResolution.Create(t, null, false, true));
    }

    [Fact]
    public void Enums_as_strings_writes_names()
    {
        var names = JsonResolution.Create(new JsonSerializerOptions(), null, enumsAsStrings: true, reflectionEnabled: true);
        var numbers = JsonResolution.Create(new JsonSerializerOptions(), null, enumsAsStrings: false, reflectionEnabled: true);

        Assert.Equal("\"Blue\"", JsonSerializer.Serialize(Shade.Blue, JsonResolution.For<Shade>(names)));
        Assert.Equal("1", JsonSerializer.Serialize(Shade.Blue, JsonResolution.For<Shade>(numbers)));
    }

    [Fact]
    public void Without_reflection_the_resolver_decides_the_enum_format()
    {
        var plain = JsonResolution.Create(new JsonSerializerOptions(), ShadeContext.Default, enumsAsStrings: true, false);
        var named = JsonResolution.Create(new JsonSerializerOptions(), ShadeNamesContext.Default, enumsAsStrings: true, false);

        Assert.Equal("1", JsonSerializer.Serialize(Shade.Blue, JsonResolution.For<Shade>(plain)));
        Assert.Equal("\"Blue\"", JsonSerializer.Serialize(Shade.Blue, JsonResolution.For<Shade>(named)));
    }

    [Fact]
    public void Template_resolver_follows_the_supplied_one()
    {
        var supplied = new RecordingResolver(ListedContext.Default);
        var own = new RecordingResolver(ShadeContext.Default);
        var template = new JsonSerializerOptions { TypeInfoResolver = own };
        var options = JsonResolution.Create(template, supplied, false, reflectionEnabled: false);

        Assert.NotNull(JsonResolution.For<Listed>(options));
        Assert.DoesNotContain(typeof(Listed), own.Requested);

        Assert.NotNull(JsonResolution.For<Shade>(options));
        Assert.Contains(typeof(Shade), supplied.Requested);
        Assert.Contains(typeof(Shade), own.Requested);

        Assert.Throws<NotSupportedException>(() => JsonResolution.For<Unlisted>(options));
    }
}
