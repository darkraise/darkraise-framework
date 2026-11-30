namespace Darkraise.Tests.Data.Guards;

// One broken guard rule: the rule, the outermost type that holds the reference, the member and position it sits in, and
// what it refers to.
internal sealed record GuardViolation(string Rule, string Type, string Member, string Position, string Target);
