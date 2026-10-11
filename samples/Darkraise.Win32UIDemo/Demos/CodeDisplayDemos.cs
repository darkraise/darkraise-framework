namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

internal static class CodeDisplayDemos
{
    private const int BlockWidth = 720;

    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "CodeDisplay",
            IconKind.Code,
            () =>
                Page(
                    "CodeDisplay",
                    "Syntax-highlighted source viewer and editor — line-number gutter, mouse selection, copy button, its own "
                        + "virtualized scrolling, and (when editable) incremental re-highlighting, undo/redo, clipboard, and indentation.",
                    Build()
                )
        );
    }

    private static Control Build()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };
        stack.Add(Section("Languages", Languages()));
        stack.Add(Section("Options", Options()));
        stack.Add(Section("Long file — vertical + horizontal scrolling (fixed 260px viewport)", LongFile()));
        stack.Add(
            Section(
                "Selection + copy — click-drag to select, press Ctrl+C (or click the copy button), then paste "
                    + "into another app (e.g. Notepad) to confirm it reached the clipboard",
                SelectionDemo()
            )
        );
        stack.Add(
            Section(
                "Right-click menu — viewer: a read-only CodeDisplay offers only Copy, Select All, Find, and Go to "
                    + "Line — Copy disables with no selection just like the editor's; Select All is the "
                    + "always-enabled route to select (then copy) everything. Everything that needs editing "
                    + "(Cut/Paste, Undo/Redo, comment toggle, rename, quick fixes, Go to Symbol) is omitted "
                    + "entirely, not just disabled — set UseBuiltInContextMenu = false to replace it with a "
                    + "host-supplied Control.ContextMenu instead. The menu is fully interactive when the "
                    + "CodeDisplay is hosted in a popover too (e.g. the </> code buttons on the Focus-visible "
                    + "ring and Border sections below).",
                RightClickViewerDemo()
            )
        );
        stack.Add(
            Section(
                "Code editor — click to focus and type. Tab/Shift+Tab indent, Enter auto-indents, Ctrl+Z/Ctrl+Y undo/redo, "
                    + "Ctrl+X/C/V cut/copy/paste (select a line, Ctrl+C, then paste into another app to verify), "
                    + "Ctrl+/ toggle comment, Alt+↑/↓ move line, Shift+Alt+↓ duplicate, Ctrl+Shift+K delete line",
                EditableDemo()
            )
        );
        stack.Add(
            Section(
                "Focus-visible ring — Tab into the editor below (click focus shows no ring)",
                """
                // A bordered CodeDisplay rings on KEYBOARD focus only (IsFocusVisible mirrors
                // CSS :focus-visible); a borderless full-bleed editor signals focus via its
                // caret + current-line band instead.
                new CodeDisplay { ReadOnly = false, Width = 720, Height = 96 }
                """,
                new CodeDisplay
                {
                    Language = CodeLanguage.CSharp,
                    Code = "// Tab here from the control above, then Shift+Tab away.",
                    Width = BlockWidth,
                    Height = 96,
                    ReadOnly = false,
                }
            )
        );
        stack.Add(
            Section(
                "Syntax scheme — SyntaxThemes registry. VS Dark/VS Light are the framework default; "
                    + "Darkraise preserves the palette shipped before the VS 2022 rewrite; Monokai, Solarized "
                    + "Dark/Light, and GitHub Dark/Light are faithful reproductions of real editor palettes. "
                    + "Every scheme's own chrome (default text, ruler, diagnostics) still tracks the live "
                    + "theme — only its nine syntax hues are fixed. Pick one to see it applied live below.",
                SyntaxSchemePicker()
            )
        );
        stack.Add(
            Section(
                "Border — theme-owned by design",
                """
                // Unlike most controls, CodeDisplay's border is theme-radius-owned: the universal
                // Control.CornerRadius / BorderThickness / BorderColor knobs are sealed and have no
                // effect here. ShowBorder is the only supported chrome knob — turn it off for a
                // full-bleed embedding (e.g. inside an outer bordered container).
                new CodeDisplay { ShowBorder = true };  // framed (default)
                new CodeDisplay { ShowBorder = false }; // full-bleed
                """,
                Labelled(
                    "ShowBorder = true (default)",
                    new CodeDisplay
                    {
                        Language = CodeLanguage.CSharp,
                        Code = "var sum = items.Where(x => x.Active).Sum(x => x.Price);",
                        Width = BlockWidth,
                        ShowBorder = true,
                    }
                ),
                Labelled(
                    "ShowBorder = false (full-bleed)",
                    new CodeDisplay
                    {
                        Language = CodeLanguage.CSharp,
                        Code = "var sum = items.Where(x => x.Active).Sum(x => x.Price);",
                        Width = BlockWidth,
                        ShowBorder = false,
                    }
                )
            )
        );
        return stack;
    }

    private static Control Languages()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Md };
        stack.Add(Sample(CodeLanguage.CSharp, "C#", CSharpSample));
        stack.Add(Sample(CodeLanguage.JavaScript, "JavaScript", JsSample));
        stack.Add(Sample(CodeLanguage.TypeScript, "TypeScript", TsSample));
        stack.Add(Sample(CodeLanguage.Python, "Python", PySample));
        stack.Add(Sample(CodeLanguage.Json, "JSON", JsonSample));
        stack.Add(Sample(CodeLanguage.Xml, "XML / HTML", XmlSample));
        stack.Add(Sample(CodeLanguage.Sql, "SQL", SqlSample));
        stack.Add(Sample(CodeLanguage.Css, "CSS", CssSample));
        stack.Add(Sample(CodeLanguage.Yaml, "YAML", YamlSample));
        stack.Add(Sample(CodeLanguage.Bash, "Bash", BashSample));
        stack.Add(Sample(CodeLanguage.Java, "Java", JavaSample));
        stack.Add(Sample(CodeLanguage.C, "C", CSample));
        stack.Add(Sample(CodeLanguage.Cpp, "C++", CppSample));
        stack.Add(Sample(CodeLanguage.Go, "Go", GoSample));
        stack.Add(Sample(CodeLanguage.Rust, "Rust", RustSample));
        stack.Add(Sample(CodeLanguage.Kotlin, "Kotlin", KotlinSample));
        stack.Add(Sample(CodeLanguage.Swift, "Swift", SwiftSample));
        stack.Add(Sample(CodeLanguage.Php, "PHP", PhpSample));
        stack.Add(Sample(CodeLanguage.Ruby, "Ruby", RubySample));
        stack.Add(Sample(CodeLanguage.Dart, "Dart", DartSample));
        stack.Add(Sample(CodeLanguage.Markdown, "Markdown", MarkdownSample));
        stack.Add(Sample(CodeLanguage.Toml, "TOML", TomlSample));
        stack.Add(Sample(CodeLanguage.Dockerfile, "Dockerfile", DockerfileSample));
        stack.Add(Sample(CodeLanguage.Ini, "INI", IniSample));
        stack.Add(Sample(CodeLanguage.GraphQl, "GraphQL", GraphQlSample));
        stack.Add(Sample(CodeLanguage.FSharp, "F#", FSharpSample));
        stack.Add(Sample(CodeLanguage.VisualBasic, "VB.NET", VisualBasicSample));
        stack.Add(Sample(CodeLanguage.PowerShell, "PowerShell", PowerShellSample));
        stack.Add(Sample(CodeLanguage.Lua, "Lua", LuaSample));
        return stack;
    }

    private static Control Options()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Md };

        stack.Add(
            Labelled(
                "No gutter, no copy button",
                new CodeDisplay
                {
                    Language = CodeLanguage.CSharp,
                    Code = "var sum = items.Where(x => x.Active).Sum(x => x.Price);",
                    Width = BlockWidth,
                    ShowLineNumbers = false,
                    ShowCopyButton = false,
                }
            )
        );

        stack.Add(
            Labelled(
                "Larger font (16px)",
                new CodeDisplay
                {
                    Language = CodeLanguage.Python,
                    Code = "def greet(name: str) -> str:\n    return f\"Hello, {name}!\"",
                    Width = BlockWidth,
                    FontSize = 16f,
                }
            )
        );

        stack.Add(
            Labelled(
                "Compact (12px) — dense reference tables and popover \"view code\"",
                new CodeDisplay
                {
                    Language = CodeLanguage.CSharp,
                    Code = "var sum = items.Where(x => x.Active).Sum(x => x.Price);\nvar avg = items.Average(x => x.Price);",
                    Width = BlockWidth,
                    FontSize = 12f,
                }
            )
        );

        stack.Add(
            Labelled(
                "Plain text (no language)",
                new CodeDisplay
                {
                    Language = CodeLanguage.PlainText,
                    Code = "Plain text renders in the default foreground colour\nwith no token highlighting applied.",
                    Width = BlockWidth,
                }
            )
        );

        return stack;
    }

    private static Control LongFile()
    {
        var cd = new CodeDisplay
        {
            Language = CodeLanguage.CSharp,
            Code = LongSample,
            Width = BlockWidth,
            Height = 260,
        };
        return cd;
    }

    private static Control EditableDemo()
    {
        return new CodeDisplay
        {
            Language = CodeLanguage.CSharp,
            Code = EditableSample,
            Width = BlockWidth,
            Height = 220,
            ReadOnly = false,
            HighlightCurrentLine = true,
        };
    }

    private static Control SelectionDemo()
    {
        var cd = new CodeDisplay
        {
            Language = CodeLanguage.TypeScript,
            Code = TsSample,
            Width = BlockWidth,
            Height = 220,
        };
        return cd;
    }

    private static Control SyntaxSchemePicker()
    {
        var cd = new CodeDisplay
        {
            Language = CodeLanguage.CSharp,
            Code = CSharpSample,
            Width = BlockWidth,
            Height = 260,
        };

        var names = SyntaxThemes.Names;
        var picker = View.SegmentedControl()
            .Items([.. names])
            .SelectedIndex(0)
            .OnSelectionChanged(i => cd.SyntaxThemeName = names[i])
            .Build();
        cd.SyntaxThemeName = names[0];

        var col = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        col.Add(picker);
        col.Add(cd);
        return col;
    }

    private static Control RightClickViewerDemo()
    {
        var cd = new CodeDisplay
        {
            Language = CodeLanguage.CSharp,
            Code = "var sum = items.Where(x => x.Active).Sum(x => x.Price);",
            Width = BlockWidth,
        };
        return cd;
    }

    private static Control Sample(CodeLanguage language, string title, string code)
    {
        var cd = new CodeDisplay
        {
            Language = language,
            Code = code,
            Width = BlockWidth,
        };
        return Labelled(title, cd);
    }

    private static Control Labelled(string title, Control body)
    {
        var col = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        col.Add(
            new Label
            {
                Text = title,
                FontWeight = 600,
                TextColor = ThemeColor.Muted,
            }
        );
        col.Add(body);
        return col;
    }

    // ─── Samples ──────────────────────────────────────────────────────────────

    private const string EditableSample = """
        // A fully editable buffer — try the shortcuts above.
        public int Fibonacci(int n)
        {
            if (n < 2)
                return n;
            return Fibonacci(n - 1) + Fibonacci(n - 2);
        }
        """;

    private const string CSharpSample = """
        using System;
        using System.Linq;

        namespace Demo;

        /// <summary>Greets people by name.</summary>
        public sealed class Greeter(string name)
        {
            private const int MaxRetries = 3;

            public string Greet(bool formal = false) =>
                formal ? $"Good day, {name}." : $"Hi {name}!";

            public static void Main()
            {
                var people = new[] { "Ada", "Linus", "Grace" };
                foreach (var p in people.Where(p => p.Length > 3))
                    Console.WriteLine(new Greeter(p).Greet(formal: true));
            }
        }
        """;

    private const string JsSample = """
        // Debounce a function call.
        export function debounce(fn, delay = 200) {
          let timer = null;
          return (...args) => {
            clearTimeout(timer);
            timer = setTimeout(() => fn(...args), delay);
          };
        }

        const log = debounce((msg) => console.log(`[${Date.now()}] ${msg}`));
        const isWord = /^[a-z]+$/i;
        log("hello world");
        """;

    private const string TsSample = """
        interface User {
          id: number;
          name: string;
          roles: readonly string[];
        }

        function findUser(users: User[], id: number): User | undefined {
          return users.find((u) => u.id === id);
        }

        const admin: User = { id: 1, name: "root", roles: ["admin"] };
        console.log(findUser([admin], 1)?.name ?? "not found");
        """;

    private const string PySample = """
        from dataclasses import dataclass


        @dataclass
        class Point:
            x: float
            y: float

            def distance(self, other: "Point") -> float:
                return ((self.x - other.x) ** 2 + (self.y - other.y) ** 2) ** 0.5


        if __name__ == "__main__":
            print(Point(0, 0).distance(Point(3, 4)))  # 5.0
        """;

    private const string JsonSample = """
        {
          "name": "darkraise",
          "version": "1.0.0",
          "private": true,
          "keywords": ["win32", "ui", "aot"],
          "engines": { "dotnet": ">=10.0" },
          "scripts": {
            "build": "dotnet build",
            "test": "dotnet test"
          }
        }
        """;

    private const string XmlSample = """
        <!DOCTYPE html>
        <html lang="en">
          <head>
            <meta charset="utf-8" />
            <title>Demo</title>
          </head>
          <body>
            <!-- main content -->
            <h1 class="title">Hello &amp; welcome</h1>
            <button id="go" disabled>Run</button>
          </body>
        </html>
        """;

    private const string SqlSample = """
        -- Top customers by revenue
        SELECT c.id, c.name, SUM(o.total) AS revenue
        FROM customers AS c
        INNER JOIN orders AS o ON o.customer_id = c.id
        WHERE o.created_at >= '2026-01-01'
        GROUP BY c.id, c.name
        HAVING SUM(o.total) > 1000
        ORDER BY revenue DESC
        LIMIT 10;
        """;

    private const string CssSample = """
        :root {
          --accent: #4f46e5;
        }

        .card {
          display: flex;
          gap: 0.5rem;
          padding: 16px;
          border-radius: 12px;
          background: var(--accent);
        }

        .card:hover {
          box-shadow: 0 4px 12px rgba(0, 0, 0, 0.2) !important;
        }
        """;

    private const string YamlSample = """
        name: build
        on:
          push:
            branches: [main]
        jobs:
          build:
            runs-on: windows-latest
            steps:
              - uses: actions/checkout@v4
              - name: Build
                run: dotnet build --configuration Release
        """;

    private const string BashSample = """
        #!/usr/bin/env bash
        set -euo pipefail

        NAME="${1:-world}"
        COUNT=3

        for i in $(seq 1 "$COUNT"); do
          echo "Hello, ${NAME} (#$i)"
        done

        exit 0
        """;

    private const string JavaSample = """
package com.example.demo;

import java.util.List;

/**
 * A greeter that says hello.
 * Multi-line Javadoc carries here.
 */
@Service
public final class Greeter {
    private static final int MAX = 3;

    public String greet(String name) {
        // build the greeting
        int count = 0xFF;
        double ratio = 3.14f;
        boolean ok = true;
        return "Hello, " + name;
    }
}
""";

    private const string CSample = """
#include <stdio.h>
#include "config.h"

#define MAX_USERS 100

/* Tracks a single connected user.
   Carries across multiple lines. */
typedef struct User {
    int id;
    char *name;
    unsigned long flags;
} User;

/** Greets the user by name. */
int greet(const User *u) {
    if (u == NULL || u->name == NULL)
        return -1;             // nothing to do
    printf("Hello, %s! id=%d\n", u->name, u->id);
    return 0;
}
""";

    private const string CppSample = """
// Greeter: prints a friendly message.
#include <iostream>
#include <string>

namespace demo {

/** Holds a name and greets. */
class Greeter {
public:
    explicit constexpr Greeter(std::string name) : name_(name) {}

    void greet() const {
        std::string text = R"(Hello, world!)";
        int count = 0x2A;
        double ratio = 3.14f;
        if (name_.empty() || count == 42) {
            std::cout << text << name_ << '\n';
        }
    }
private:
    std::string name_ = "anonymous";
};

}  // namespace demo
""";

    private const string GoSample = """
// Package mathx provides small math helpers.
package mathx

import (
	"errors"
	"fmt"
)

/* Pi is an approximation
   used by Circle. */
const Pi float64 = 3.14159

func Area(r float64) float64 {
	if r < 0 {
		return 0
	}
	return Pi * r * r
}

func main() {
	items := make([]int, 0)
	n := len(items)
	fmt.Println(n, nil, true)
}
""";

    private const string RustSample = """
//! Crate-level docs for the geometry module.
use std::collections::HashMap;

/// Computes the area of shapes.
#[derive(Debug, Clone)]
pub struct Circle {
    radius: f64,
}

impl Circle {
    pub fn area(&self) -> f64 {
        let pi = 3.14159_f64;
        /* nested /* block */ comment */
        pi * self.radius * self.radius
    }
}

fn main() {
    let count: u32 = 0xFF;
    let life: &'static str = "hello\n";
    let label = r#"radius = "big""#;
    println!("{} area={}", label, Circle { radius: 2.0 }.area());
    match count {
        0 => println!("none"),
        _ => println!("some {}", count),
    }
}
""";

    private const string KotlinSample = """
package com.example.demo

import kotlin.math.PI

/**
 * Computes the area of a circle.
 * KDoc spans multiple lines.
 */
@JvmStatic
data class Circle(val radius: Double) {
    // A single-line comment
    val name: String = "unit circle"
    val count: Int = 0xFF

    fun area(): Double {
        val factor = 2.0
        return PI * radius * radius / factor
    }

    companion object {
        fun unit(): Circle = Circle(1.0)
    }
}
""";

    private const string SwiftSample = """
// A simple banking model in Swift.
import Foundation

/// Represents a single account holder.
struct Account {
    let owner: String
    var balance: Double = 0.0
    let id: Int = 0x1F

    /* Deposits a positive
       amount /* nested note */ into the account. */
    @discardableResult
    mutating func deposit(_ amount: Double) -> Bool {
        guard amount > 0 else { return false }
        balance += amount
        return true
    }

    func validRange() -> ClosedRange<Int> {
        return 1...5
    }
}
""";

    private const string PhpSample = """
&lt;placeholder&gt;
""";

    private const string RubySample = """
# Greeter builds friendly messages.
=begin
A multi-line block comment
spanning several lines.
=end
require "json"

class Greeter
  attr_accessor :name

  def initialize(name)
    @name = name
    @count = 0
  end

  def greet(loud = false)
    @count += 1
    message = "Hello, #{@name}!"
    return message.upcase if loud
    message
  end
end

person = Greeter.new(:ada)
puts person.greet(true) unless person.nil?
""";

    private const string DartSample = """
/// A 2D point with an optional [label].
library geometry;

import 'dart:math' as math;

/* a multi-line
   block comment */
@immutable
class Point {
  final double x, y;
  final String label;
  const Point(this.x, this.y, {this.label = 'origin'});

  double get magnitude => math.sqrt(x * x + y * y);

  static Future<Point> load(int id) async {
    await Future.delayed(Duration(milliseconds: 100));
    const raw = r'no\escape\here';
    final hex = 0xFF, big = 1_000_000, pi = 3.14e0;
    return Point(hex.toDouble(), pi);
  }
}
""";

    private const string MarkdownSample = """

<!-- Project README -->
# Darkraise 1.0

A **fast** and _zero-dependency_ framework.

## Install

Run `dotnet add package Darkraise` to begin.

> Note: requires .NET 10 or newer.

- First item
- Second item
1. Step one
2. Step two

See the [guide](https://example.com/docs) for details.

```csharp
var x = 42;
Console.WriteLine(x);
```

""";

    private const string TomlSample = """
# Darkraise service configuration
title = "Edge Gateway"
enabled = true
retries = 0

[server]
host = "127.0.0.1"
port = 8080
load_factor = 3.14
mask = 0xDEAD_BEEF
ports = [80, 443, 8080]
limits = { soft = 1_000, hard = 5_000 }
data_dir = '/srv/data'

[[routes]]
path = "/api/v1"
secure = false
""";

    private const string DockerfileSample = """
FROM
""";

    private const string IniSample = """
; Application configuration
# Edit values below the section headers

[database]
host = localhost
port = 5432
name = "Ada Lovelace"
password = 's3cr3t'
timeout = 30.5
enabled = true ; on by default
ssl = off

[logging]
level: debug
path = C:\logs\app.log
max_size = 10
verbose = no
""";

    private const string GraphQlSample = """
N/A
""";

    private const string FSharpSample = """
/// Computes statistics over a sequence of samples.
module Analytics.Stats

open System

[<Struct>]
type Summary = { Count: int; Mean: float }

// Build a summary, ignoring non-finite values.
let summarize (values: float list) : Summary option =
    match values |> List.filter Double.IsFinite with
    | [] -> None
    | xs ->
        let total = List.sum xs
        let n = List.length xs
        (* nested (* depth *) check, then divide *)
        Some { Count = n; Mean = total / float n }
""";

    private const string VisualBasicSample = """
' Greeter module demonstrates VB.NET highlighting.
Imports System

''' <summary>Builds greetings for people.</summary>
Public Module Greeter
    Private ReadOnly DefaultName As String = "World"
    Public Const MaxRetries As Integer = 3
    Dim mask As Integer = &HFF

    Public Function Greet(ByVal name As String) As String
        If String.IsNullOrEmpty(name) Then
            name = DefaultName
        End If
        Dim ok As Boolean = True
        REM legacy trailing note below
        Return "Hello, " & name & "!"  ' done
    End Function
End Module
""";

    private const string PowerShellSample = """
&lt;#
  Backup helper. This block comment carries across lines.
#&gt;
using namespace System.IO

function Backup-Folder {
    param([string]$Source, [int]$Keep = 5)

    $items = Get-ChildItem -Path $Source -Recurse
    $stamp = "backup_$($items.Count)"
    foreach ($file in $items) {
        if ($file.Length -gt 1024 -and $null -ne $file) {
            Write-Output "Copying $($file.Name)"  # log it
        }
    }
    return $true
}
""";

    private const string LuaSample = """
-- Vector utility module.
local Vector = {}
Vector.__index = Vector

--[[ Long comment block
     spanning multiple lines. ]]

function Vector.new(x, y)
  local self = setmetatable({}, Vector)
  self.x = tonumber(x) or 0.0
  self.y = y or 0x1F
  return self
end

function Vector:length()
  return math.sqrt(self.x ^ 2 + self.y ^ 2)
end

local label = [[name: ]] .. "v" .. '!'
if Vector ~= nil and #label > 0 then
  print("ready", true)
end
""";

    private const string LongSample = """
        using System;
        using System.Collections.Generic;
        using System.Linq;

        namespace Darkraise.Demo;

        // A long sample with both many lines (vertical scroll) and one intentionally very long line (horizontal scroll).
        public class InventoryService
        {
            private readonly Dictionary<string, int> _stock = new();

            public void Add(string sku, int quantity)
            {
                if (quantity <= 0)
                    throw new ArgumentOutOfRangeException(nameof(quantity));
                _stock[sku] = _stock.TryGetValue(sku, out var current) ? current + quantity : quantity;
            }

            public bool TryReserve(string sku, int quantity)
            {
                if (!_stock.TryGetValue(sku, out var current) || current < quantity)
                    return false;
                _stock[sku] = current - quantity;
                return true;
            }

            public IReadOnlyList<string> LowStock(int threshold) =>
                _stock.Where(kv => kv.Value < threshold).OrderBy(kv => kv.Value).Select(kv => $"{kv.Key} ({kv.Value})").ToList();

            public int Total => _stock.Values.Sum();

            public void Report()
            {
                Console.WriteLine($"Distinct SKUs: {_stock.Count}, total units: {Total}");
                foreach (var (sku, qty) in _stock.OrderByDescending(kv => kv.Value))
                    Console.WriteLine($"  {sku,-12} {qty,6}");
            }
        }
        """;
}
