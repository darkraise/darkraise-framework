using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Darkraise.Games.SpaceRanger.Quests.Io;
using Darkraise.Games.SpaceRanger.Quests.Model;
using Xunit;

namespace Darkraise.Tests.Games.SpaceRanger.Quests;

public sealed class QuestModelCopyTests
{
    public static IEnumerable<object[]> CopyableTypes() =>
        new[]
        {
            typeof(QuestLocation),
            typeof(QuestLocationText),
            typeof(QuestJump),
            typeof(QuestJumpCondition),
            typeof(QuestParameter),
            typeof(QuestParameterRange),
            typeof(QuestParameterChange),
            typeof(QuestStrings),
        }.Select(t => new object[] { t });

    [Theory]
    [MemberData(nameof(CopyableTypes))]
    public void Clone_copies_every_property_and_shares_nothing(Type type)
    {
        object source = Populate(type, 1);

        object copy = type.GetMethod("Clone")!.Invoke(source, null)!;

        AssertCopied(source, copy, type.Name);
    }

    [Theory]
    [MemberData(nameof(CopyableTypes))]
    public void CopyFrom_keeps_the_receiver_and_its_lists(Type type)
    {
        object source = Populate(type, 1);
        object target = Populate(type, 50);
        var listsBefore = Properties(type).Where(p => IsList(p.PropertyType)).Select(p => p.GetValue(target)).ToArray();

        type.GetMethod("CopyFrom")!.Invoke(target, [source]);

        AssertCopied(source, target, type.Name);
        var listsAfter = Properties(type).Where(p => IsList(p.PropertyType)).Select(p => p.GetValue(target)).ToArray();
        for (int i = 0; i < listsBefore.Length; i++)
            Assert.Same(listsBefore[i], listsAfter[i]);
    }

    [Theory]
    [MemberData(nameof(CopyableTypes))]
    public void CopyFrom_itself_changes_nothing(Type type)
    {
        object subject = Populate(type, 1);
        object expected = Populate(type, 1);

        type.GetMethod("CopyFrom")!.Invoke(subject, [subject]);

        AssertCopied(expected, subject, type.Name);
    }

    [Fact]
    public void CloneProperties_copies_every_header_field_and_no_location_or_jump()
    {
        var source = new QuestDocument();
        int n = 0;
        foreach (var p in WritableDocumentProperties())
            p.SetValue(source, ValueFor(p.PropertyType, ++n));
        source.Strings.CopyFrom((QuestStrings)Populate(typeof(QuestStrings), 3));
        source.Parameters.Add((QuestParameter)Populate(typeof(QuestParameter), 5));
        source.Locations.Add(new QuestLocation { Id = 1 });
        source.Jumps.Add(new QuestJump { Id = 1 });

        var copy = source.CloneProperties();

        foreach (var p in WritableDocumentProperties())
            Assert.True(Equals(p.GetValue(source), p.GetValue(copy)), p.Name);
        AssertCopied(source.Strings, copy.Strings, "Strings");
        Assert.Single(copy.Parameters);
        AssertCopied(source.Parameters[0], copy.Parameters[0], "Parameters[0]");
        Assert.Empty(copy.Locations);
        Assert.Empty(copy.Jumps);

        var target = new QuestDocument();
        target.Locations.Add(new QuestLocation { Id = 7 });
        var parameters = target.Parameters;
        var strings = target.Strings;
        target.CopyPropertiesFrom(copy);
        Assert.Same(parameters, target.Parameters);
        Assert.Same(strings, target.Strings);
        foreach (var p in WritableDocumentProperties())
            Assert.True(Equals(p.GetValue(source), p.GetValue(target)), p.Name);
        AssertCopied(source.Parameters[0], target.Parameters[0], "Parameters[0]");
        Assert.Equal(7, Assert.Single(target.Locations).Id);
    }

    [Theory]
    [MemberData(nameof(QuestFixtures.All), MemberType = typeof(QuestFixtures))]
    public void Properties_copied_into_a_fresh_read_write_back_byte_for_byte(string name)
    {
        byte[] original = QuestFixtures.Load(name);
        var properties = QuestReader.Read(original).CloneProperties();
        var target = QuestReader.Read(original);

        target.CopyPropertiesFrom(properties);

        Assert.Equal(original, QuestWriter.Write(target));
    }

    [Theory]
    [MemberData(nameof(QuestFixtures.All), MemberType = typeof(QuestFixtures))]
    public void Every_location_and_jump_cloned_into_a_fresh_read_writes_back_byte_for_byte(string name)
    {
        byte[] original = QuestFixtures.Load(name);
        var source = QuestReader.Read(original);
        var target = QuestReader.Read(original);

        for (int i = 0; i < source.Locations.Count; i++)
            target.Locations[i].CopyFrom(source.Locations[i].Clone());
        for (int i = 0; i < source.Jumps.Count; i++)
            target.Jumps[i].CopyFrom(source.Jumps[i].Clone());

        Assert.Equal(original, QuestWriter.Write(target));
    }

    [Theory]
    [MemberData(nameof(QuestFixtures.All), MemberType = typeof(QuestFixtures))]
    public void Every_location_and_jump_copied_into_a_new_object_writes_back_byte_for_byte(string name)
    {
        byte[] original = QuestFixtures.Load(name);
        var source = QuestReader.Read(original);
        var target = QuestReader.Read(original);

        for (int i = 0; i < source.Locations.Count; i++)
        {
            var fresh = new QuestLocation();
            fresh.CopyFrom(source.Locations[i]);
            target.Locations[i] = fresh;
        }
        for (int i = 0; i < source.Jumps.Count; i++)
        {
            var fresh = new QuestJump();
            fresh.CopyFrom(source.Jumps[i]);
            target.Jumps[i] = fresh;
        }

        Assert.Equal(original, QuestWriter.Write(target));
    }

    private static IEnumerable<PropertyInfo> WritableDocumentProperties() =>
        typeof(QuestDocument).GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanWrite);

    private static IEnumerable<PropertyInfo> Properties(Type type) =>
        type.GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.CanWrite || IsList(p.PropertyType));

    private static bool IsList(Type type) => type.IsGenericType && type.GetGenericTypeDefinition() == typeof(List<>);

    private static object Populate(Type type, int seed)
    {
        object instance = Activator.CreateInstance(type)!;
        int n = seed;
        foreach (var p in Properties(type))
        {
            n++;
            if (IsList(p.PropertyType))
            {
                var list = (IList)p.GetValue(instance)!;
                Type element = p.PropertyType.GetGenericArguments()[0];
                list.Add(element == typeof(int) ? 40 + n : Populate(element, n * 10));
                list.Add(element == typeof(int) ? 80 + n : Populate(element, n * 10 + 5));
            }
            else if (p.PropertyType == typeof(string) && n % 3 == 0)
            {
                p.SetValue(instance, null);
            }
            else
            {
                p.SetValue(instance, ValueFor(p.PropertyType, n));
            }
        }
        return instance;
    }

    private static object ValueFor(Type type, int n)
    {
        if (type == typeof(int))
            return 1000 + n;
        if (type == typeof(uint))
            return (uint)(2000 + n);
        if (type == typeof(byte))
            return (byte)(100 + n % 100);
        if (type == typeof(double))
            return 0.5 + n;
        if (type == typeof(string))
            return $"text {n}";
        if (type.IsEnum)
            return Enum.ToObject(type, (byte)(7 + n % 100));
        throw new InvalidOperationException($"No test value for {type}.");
    }

    private static void AssertCopied(object source, object copy, string path)
    {
        Assert.NotSame(source, copy);
        foreach (var p in Properties(source.GetType()))
        {
            object? expected = p.GetValue(source);
            object? actual = p.GetValue(copy);
            string where = $"{path}.{p.Name}";
            if (IsList(p.PropertyType))
            {
                var e = (IList)expected!;
                var a = (IList)actual!;
                Assert.NotSame(e, a);
                Assert.True(e.Count == a.Count, $"{where}: {e.Count} elements, copy has {a.Count}");
                for (int i = 0; i < e.Count; i++)
                {
                    if (e[i] is int)
                        Assert.Equal(e[i], a[i]);
                    else
                        AssertCopied(e[i]!, a[i]!, $"{where}[{i}]");
                }
            }
            else
            {
                Assert.True(Equals(expected, actual), $"{where}: expected {expected}, got {actual}");
            }
        }
    }
}
