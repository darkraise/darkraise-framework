# Darkraise.Testing

`Darkraise.Testing` is this repository's own test framework: a runner that schedules test cases under a worker cap with groups, resources and timeouts and writes a journal, TRX and JUnit reports; an authoring surface with xUnit's names and a reflection-free `Assert`; and, in `Darkraise.Testing.Generators`, a source generator that turns attributed test methods into a registry and an entry point, so a test project runs under the JIT and NativeAOT alike.

## Assertion census

The census was taken on 2026-11-30 at commit 34e361ce2: every `Xunit.Assert` and `Xunit.Record` overload that `tests/Darkraise.Tests` binds, by semantic model, with its uses in the whole suite and in the proof slice (`tests/Darkraise.Tests/IO` and `tests/Darkraise.Tests/Text`).

| Overload | Core suite uses | Slice uses | Status |
|---|---|---|---|
| `Assert.All<T>(System.Collections.Generic.IEnumerable<T>, System.Action<T>)` | 213 | 19 | implemented |
| `Assert.Collection<T>(System.Collections.Generic.IEnumerable<T>, params System.Action<T>[])` | 4 | 0 | implemented |
| `Assert.Contains(string, string)` | 265 | 19 | implemented |
| `Assert.Contains(string, string, System.StringComparison)` | 294 | 69 | implemented |
| `Assert.Contains<T>(System.Collections.Generic.IEnumerable<T>, System.Predicate<T>)` | 168 | 9 | implemented |
| `Assert.Contains<T>(T, System.Collections.Generic.HashSet<T>)` | 25 | 3 | implemented |
| `Assert.Contains<T>(T, System.Collections.Generic.IEnumerable<T>)` | 175 | 18 | implemented |
| `Assert.Contains<T>(T, System.Collections.Generic.IReadOnlySet<T>)` | 6 | 0 | implemented |
| `Assert.Contains<T>(T, System.Collections.Generic.SortedSet<T>)` | 14 | 0 | implemented |
| `Assert.DoesNotContain(string, string)` | 22 | 3 | implemented |
| `Assert.DoesNotContain(string, string, System.StringComparison)` | 50 | 0 | implemented |
| `Assert.DoesNotContain<T>(System.Collections.Generic.IEnumerable<T>, System.Predicate<T>)` | 99 | 0 | implemented |
| `Assert.DoesNotContain<T>(T, System.Collections.Generic.HashSet<T>)` | 7 | 0 | implemented |
| `Assert.DoesNotContain<T>(T, System.Collections.Generic.IEnumerable<T>)` | 28 | 1 | implemented |
| `Assert.DoesNotContain<T>(T, System.Collections.Generic.IReadOnlySet<T>)` | 2 | 0 | implemented |
| `Assert.DoesNotMatch(string, string)` | 1 | 0 | implemented |
| `Assert.Empty(System.Collections.IEnumerable)` | 491 | 38 | implemented |
| `Assert.Empty(string)` | 5 | 0 | implemented |
| `Assert.EndsWith(string, string)` | 22 | 0 | implemented |
| `Assert.EndsWith(string, string, System.StringComparison)` | 10 | 0 | implemented |
| `Assert.Equal(System.DateTime, System.DateTime)` | 12 | 0 | implemented |
| `Assert.Equal(System.DateTimeOffset, System.DateTimeOffset)` | 7 | 0 | implemented |
| `Assert.Equal(double, double, double)` | 61 | 0 | implemented |
| `Assert.Equal(double, double, int)` | 71 | 0 | implemented |
| `Assert.Equal(float, float, float)` | 49 | 0 | implemented |
| `Assert.Equal(float, float, int)` | 137 | 0 | implemented |
| `Assert.Equal(string, string)` | 2509 | 252 | implemented |
| `Assert.Equal(string, string, bool, bool, bool, bool)` | 8 | 0 | implemented |
| `Assert.Equal<T>(System.Collections.Generic.IEnumerable<T>, System.Collections.Generic.IEnumerable<T>)` | 383 | 19 | implemented |
| `Assert.Equal<T>(System.ReadOnlySpan<T>, System.ReadOnlySpan<T>)` | 1 | 0 | implemented |
| `Assert.Equal<T>(System.ReadOnlySpan<T>, T[])` | 61 | 3 | implemented |
| `Assert.Equal<T>(T, T)` | 6246 | 288 | implemented |
| `Assert.Equal<T>(T, T, System.Collections.Generic.IEqualityComparer<T>)` | 1 | 0 | implemented |
| `Assert.Equal<T>(T[], T[])` | 789 | 49 | implemented |
| `Assert.Equivalent(object, object, bool)` | 1 | 0 | excluded: not in the surface of spec §3.3 |
| `Assert.Fail(string)` | 32 | 0 | implemented |
| `Assert.False(bool)` | 831 | 40 | implemented |
| `Assert.False(bool, string)` | 67 | 0 | implemented |
| `Assert.False(bool?)` | 3 | 0 | implemented |
| `Assert.InRange<T>(T, T, T)` | 243 | 3 | implemented |
| `Assert.IsAssignableFrom<T>(object)` | 14 | 0 | implemented |
| `Assert.IsType<T>(object)` | 327 | 15 | implemented |
| `Assert.IsType<T>(object, bool)` | 1 | 0 | implemented |
| `Assert.Matches(System.Text.RegularExpressions.Regex, string)` | 1 | 0 | implemented |
| `Assert.Matches(string, string)` | 34 | 0 | implemented |
| `Assert.NotEmpty(System.Collections.IEnumerable)` | 73 | 4 | implemented |
| `Assert.NotEqual<T>(T, T)` | 142 | 2 | implemented |
| `Assert.NotEqual<T>(T[], T[])` | 24 | 0 | implemented |
| `Assert.NotInRange<T>(T, T, T)` | 1 | 0 | implemented |
| `Assert.NotNull(object)` | 440 | 106 | implemented |
| `Assert.NotNull<T>(T?)` | 45 | 0 | implemented |
| `Assert.NotSame(object, object)` | 41 | 4 | implemented |
| `Assert.Null(object)` | 625 | 56 | implemented |
| `Assert.Null<T>(T?)` | 76 | 1 | implemented |
| `Assert.Same(object, object)` | 387 | 111 | implemented |
| `Assert.Single<T>(System.Collections.Generic.IEnumerable<T>)` | 565 | 46 | implemented |
| `Assert.Single<T>(System.Collections.Generic.IEnumerable<T>, System.Predicate<T>)` | 50 | 0 | implemented |
| `Assert.Skip(string)` | 15 | 0 | implemented |
| `Assert.SkipUnless(bool, string)` | 36 | 0 | implemented |
| `Assert.StartsWith(string, string)` | 43 | 0 | implemented |
| `Assert.StartsWith(string, string, System.StringComparison)` | 31 | 0 | implemented |
| `Assert.Throws(System.Type, System.Func<object>)` | 1 | 0 | implemented |
| `Assert.Throws<T>(System.Action)` | 209 | 53 | implemented |
| `Assert.Throws<T>(System.Func<object>)` | 607 | 123 | implemented |
| `Assert.ThrowsAny<T>(System.Action)` | 14 | 0 | implemented |
| `Assert.ThrowsAny<T>(System.Func<object>)` | 50 | 12 | implemented |
| `Assert.ThrowsAnyAsync<T>(System.Func<System.Threading.Tasks.Task>)` | 64 | 0 | implemented |
| `Assert.ThrowsAsync<T>(System.Func<System.Threading.Tasks.Task>)` | 241 | 1 | implemented |
| `Assert.True(bool)` | 1744 | 73 | implemented |
| `Assert.True(bool, string)` | 1171 | 8 | implemented |
| `Assert.True(bool?)` | 7 | 0 | implemented |
| `Record.Exception(System.Action)` | 10 | 2 | implemented |
| `Record.Exception(System.Func<object>)` | 1 | 1 | implemented |
| `Record.ExceptionAsync(System.Func<System.Threading.Tasks.Task>)` | 10 | 0 | implemented |
