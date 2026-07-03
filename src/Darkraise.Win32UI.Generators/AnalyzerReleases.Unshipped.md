; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
DRUI001 | Drui | Error | XML parse failure in a .drui file
DRUI002 | Drui | Error | Unknown element in .drui markup
DRUI003 | Drui | Error | Missing required attribute on a .drui element
DRUI004 | Drui | Error | .drui view declares no root control element
DRUI005 | Drui | Error | Unknown attribute on a .drui element
DRUI006 | Drui | Error | ViewModel type was not found in the compilation
DRUI007 | Drui | Error | {Bind} target has no accessible ViewModel property
DRUI009 | Drui | Error | Invalid value for a .drui attribute
DRUI010 | Drui | Error | Attribute does not support {Bind}
DRUI011 | Drui | Error | CommandParameter attribute present without a Command attribute
DRUI012 | Drui | Error | ViewModel type does not derive from Darkraise.Mvvm.DarkraiseScreen
DRUI013 | Drui | Error | .drui element contains more than one control element where at most one is allowed
DRUI014 | Drui | Error | Command property does not implement System.Windows.Input.ICommand
