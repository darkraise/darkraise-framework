; Unshipped analyzer release
; https://github.com/dotnet/roslyn-analyzers/blob/main/src/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
DRUI001 | Drui | Error | XML parse failure in a .drui file
DRUI002 | Drui | Error | Unknown element in .drui markup
DRUI003 | Drui | Error | Missing required attribute on a .drui element
DRUI004 | Drui | Error | .drui view declares no root control element
DRUI005 | Drui | Error | Unknown .drui attribute
DRUI006 | Drui | Error | ViewModel type not found
DRUI007 | Drui | Error | ViewModel property not found
DRUI008 | Drui | Error | Feature not supported in compiled draml views
DRUI009 | Drui | Error | Invalid .drui attribute value
DRUI010 | Drui | Error | Attribute does not support {Bind}
DRUI011 | Drui | Error | CommandParameter without Command
DRUI012 | Drui | Error | ViewModel does not derive from DarkraiseScreen
DRUI013 | Drui | Error | Invalid .drui element content
DRUI014 | Drui | Error | Command property is not an ICommand
DRUI020 | Theming | Warning | Hardcoded theme literal (color/font-family/radius/padding-gap/font-weight/font-size/duration) in Controls/** or Builder/**
