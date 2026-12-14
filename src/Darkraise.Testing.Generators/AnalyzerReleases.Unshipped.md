; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
DRTEST001 | Darkraise.Testing | Error | Generic test method
DRTEST002 | Darkraise.Testing | Error | Open generic test class
DRTEST003 | Darkraise.Testing | Error | Parameter the registry cannot pass
DRTEST004 | Darkraise.Testing | Error | Async void test method
DRTEST005 | Darkraise.Testing | Error | Test the registry cannot reach
DRTEST006 | Darkraise.Testing | Error | Test class the registry cannot construct
DRTEST007 | Darkraise.Testing | Error | Two test methods with one name
DRTEST008 | Darkraise.Testing | Error | Theory without data
DRTEST009 | Darkraise.Testing | Error | InlineData row that does not fit
DRTEST010 | Darkraise.Testing | Error | MemberData member the registry cannot read
DRTEST011 | Darkraise.Testing | Error | Unsupported test return type
DRTEST012 | Darkraise.Testing | Error | Fact with parameters
DRTEST013 | Darkraise.Testing | Error | Test method in a struct
DRTEST014 | Darkraise.Testing | Error | Platform entry point present
DRTEST015 | Darkraise.Testing | Error | Discarded asynchronous assertion
DRTEST016 | Darkraise.Testing | Error | Asynchronous callback passed to a synchronous check
DRTEST017 | Darkraise.Testing | Error | Invalid test execution policy
