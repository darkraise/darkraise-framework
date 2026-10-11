namespace Darkraise.Win32UI.Tests.CodeHighlighting;

using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Graphics;

/// <summary>
/// Samples and semantic checks for the languages added on top of the original built-in set. Each
/// sample runs through the structural invariant harness; per-language facts pin unambiguous colouring.
/// </summary>
public class NewLanguageTokenizerTests
{
    public const string Java = """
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

    public const string C = """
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

    public const string Cpp = """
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

    public const string Go = """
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

    public const string Rust = """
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

    public const string Kotlin = """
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

    public const string Swift = """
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

    public const string Php = """
&lt;placeholder&gt;
""";

    public const string Ruby = """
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

    public const string Dart = """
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

    public const string Markdown = """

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

    public const string Toml = """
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

    public const string Dockerfile = """
FROM
""";

    public const string Ini = """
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

    public const string GraphQl = """
N/A
""";

    public const string FSharp = """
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

    public const string VisualBasic = """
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

    public const string PowerShell = """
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

    public const string Lua = """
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

    public static TheoryData<CodeLanguage, string> Samples =>
        new()
        {
            { CodeLanguage.Java, Java },
            { CodeLanguage.C, C },
            { CodeLanguage.Cpp, Cpp },
            { CodeLanguage.Go, Go },
            { CodeLanguage.Rust, Rust },
            { CodeLanguage.Kotlin, Kotlin },
            { CodeLanguage.Swift, Swift },
            { CodeLanguage.Php, Php },
            { CodeLanguage.Ruby, Ruby },
            { CodeLanguage.Dart, Dart },
            { CodeLanguage.Markdown, Markdown },
            { CodeLanguage.Toml, Toml },
            { CodeLanguage.Dockerfile, Dockerfile },
            { CodeLanguage.Ini, Ini },
            { CodeLanguage.GraphQl, GraphQl },
            { CodeLanguage.FSharp, FSharp },
            { CodeLanguage.VisualBasic, VisualBasic },
            { CodeLanguage.PowerShell, PowerShell },
            { CodeLanguage.Lua, Lua },
        };

    [Theory]
    [MemberData(nameof(Samples))]
    public void Invariants_Hold(CodeLanguage lang, string code) => Tok.AssertInvariants(lang, code);

    [Fact]
    public void Java_Semantics()
    {
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.Java, "public final class Greeter {", "class"));
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.Java, "public final class Greeter {", "public"));
        Assert.Equal(TokenKind.ControlKeyword, Tok.KindOf(CodeLanguage.Java, "if (x) return y;", "return"));
        Assert.Equal(TokenKind.Type, Tok.KindOf(CodeLanguage.Java, "int count = 0xFF;", "int"));
        Assert.Equal(TokenKind.Number, Tok.KindOf(CodeLanguage.Java, "int count = 0xFF;", "0xFF"));
        Assert.Equal(TokenKind.Constant, Tok.KindOf(CodeLanguage.Java, "boolean ok = true;", "true"));
        Assert.Equal(TokenKind.StringLiteral, Tok.KindOf(CodeLanguage.Java, "return \"Hello, \" + name;", "\"Hello, \""));
        Assert.Equal(TokenKind.Comment, Tok.KindOf(CodeLanguage.Java, "x = 1; // note", "// note"));
        Assert.Equal(TokenKind.Annotation, Tok.KindOf(CodeLanguage.Java, "@Override public void run() {}", "@Override"));
        Assert.Equal(TokenKind.DocComment, Tok.KindOf(CodeLanguage.Java, "/** A summary. */", "A summary"));
    }

    [Fact]
    public void C_Semantics()
    {
        Assert.Equal(TokenKind.Preprocessor, Tok.KindOf(CodeLanguage.C, "#include <stdio.h>", "#include"));
        Assert.Equal(TokenKind.StringLiteral, Tok.KindOf(CodeLanguage.C, "#include <stdio.h>", "<stdio.h>"));
        Assert.Equal(TokenKind.Type, Tok.KindOf(CodeLanguage.C, "int main(void) {", "int"));
        Assert.Equal(TokenKind.Function, Tok.KindOf(CodeLanguage.C, "int main(void) {", "main"));
        Assert.Equal(TokenKind.ControlKeyword, Tok.KindOf(CodeLanguage.C, "if (x > 0) return 1;", "return"));
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.C, "typedef struct Node Node;", "typedef"));
        Assert.Equal(TokenKind.Number, Tok.KindOf(CodeLanguage.C, "unsigned long total = 0xFF;", "0xFF"));
        Assert.Equal(TokenKind.StringLiteral, Tok.KindOf(CodeLanguage.C, "char *s = \"hello\";", "\"hello\""));
        Assert.Equal(TokenKind.Constant, Tok.KindOf(CodeLanguage.C, "ptr = NULL;", "NULL"));
        Assert.Equal(TokenKind.Comment, Tok.KindOf(CodeLanguage.C, "x = 1; // trailing", "// trailing"));
    }

    [Fact]
    public void Cpp_Semantics()
    {
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.Cpp, "class Greeter {", "class"));
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.Cpp, "namespace demo {", "namespace"));
        Assert.Equal(TokenKind.ControlKeyword, Tok.KindOf(CodeLanguage.Cpp, "if (x) return y;", "return"));
        Assert.Equal(TokenKind.Type, Tok.KindOf(CodeLanguage.Cpp, "int count = 0;", "int"));
        Assert.Equal(TokenKind.Number, Tok.KindOf(CodeLanguage.Cpp, "int count = 0x2A;", "0x2A"));
        Assert.Equal(TokenKind.StringLiteral, Tok.KindOf(CodeLanguage.Cpp, "auto s = \"hello\";", "\"hello\""));
        Assert.Equal(TokenKind.Constant, Tok.KindOf(CodeLanguage.Cpp, "bool ok = nullptr;", "nullptr"));
        Assert.Equal(TokenKind.Comment, Tok.KindOf(CodeLanguage.Cpp, "x = 1; // note", "// note"));
        Assert.Equal(TokenKind.Preprocessor, Tok.KindOf(CodeLanguage.Cpp, "#include <iostream>", "#include"));
        Assert.Equal(TokenKind.Operator, Tok.KindOf(CodeLanguage.Cpp, "a::b", "::"));
    }

    [Fact]
    public void Go_Semantics()
    {
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.Go, "func Area(r float64) float64 {", "func"));
        Assert.Equal(TokenKind.Function, Tok.KindOf(CodeLanguage.Go, "func main() {", "main"));
        Assert.Equal(TokenKind.ControlKeyword, Tok.KindOf(CodeLanguage.Go, "if r < 0 {", "if"));
        Assert.Equal(TokenKind.ControlKeyword, Tok.KindOf(CodeLanguage.Go, "return Pi * r", "return"));
        Assert.Equal(TokenKind.Type, Tok.KindOf(CodeLanguage.Go, "const Pi float64 = 3.14159", "float64"));
        Assert.Equal(TokenKind.Number, Tok.KindOf(CodeLanguage.Go, "const Pi float64 = 3.14159", "3.14159"));
        Assert.Equal(TokenKind.StringLiteral, Tok.KindOf(CodeLanguage.Go, "msg := \"hello\"", "\"hello\""));
        Assert.Equal(TokenKind.Operator, Tok.KindOf(CodeLanguage.Go, "items := make([]int, 0)", ":="));
        Assert.Equal(TokenKind.Function, Tok.KindOf(CodeLanguage.Go, "n := len(items)", "len"));
        Assert.Equal(TokenKind.Constant, Tok.KindOf(CodeLanguage.Go, "return nil", "nil"));
        Assert.Equal(TokenKind.Comment, Tok.KindOf(CodeLanguage.Go, "// helper function", "// helper function"));
    }

    [Fact]
    public void Rust_Semantics()
    {
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.Rust, "pub struct Circle {", "struct"));
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.Rust, "pub fn area(&self) -> f64 {", "fn"));
        Assert.Equal(TokenKind.ControlKeyword, Tok.KindOf(CodeLanguage.Rust, "match count {", "match"));
        Assert.Equal(TokenKind.Type, Tok.KindOf(CodeLanguage.Rust, "let count: u32 = 0xFF;", "u32"));
        Assert.Equal(TokenKind.Number, Tok.KindOf(CodeLanguage.Rust, "let count: u32 = 0xFF;", "0xFF"));
        Assert.Equal(TokenKind.StringLiteral, Tok.KindOf(CodeLanguage.Rust, "let s = \"hello\";", "\"hello\""));
        Assert.Equal(TokenKind.Constant, Tok.KindOf(CodeLanguage.Rust, "let x = None;", "None"));
        Assert.Equal(TokenKind.Comment, Tok.KindOf(CodeLanguage.Rust, "let x = 1; // note", "// note"));
        Assert.Equal(TokenKind.DocComment, Tok.KindOf(CodeLanguage.Rust, "//! Crate docs.", "//! Crate docs."));
        Assert.Equal(TokenKind.Annotation, Tok.KindOf(CodeLanguage.Rust, "#[derive(Debug)]", "#[derive(Debug)]"));
        Assert.Equal(TokenKind.Function, Tok.KindOf(CodeLanguage.Rust, "println!(\"hi\");", "println"));
        Assert.Equal(TokenKind.StringLiteral, Tok.KindOf(CodeLanguage.Rust, "let c = 'x';", "'x'"));
        Assert.Equal(TokenKind.Annotation, Tok.KindOf(CodeLanguage.Rust, "let r: &'static str = x;", "'static"));
        Assert.Equal(TokenKind.StringLiteral, Tok.KindOf(CodeLanguage.Rust, "let s = r#\"raw\"#;", "r#\"raw\"#"));
    }

    [Fact]
    public void Kotlin_Semantics()
    {
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.Kotlin, "data class Circle(val radius: Double) {", "data"));
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.Kotlin, "data class Circle(val radius: Double) {", "class"));
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.Kotlin, "    val name: String = \"unit circle\"", "val"));
        Assert.Equal(TokenKind.Type, Tok.KindOf(CodeLanguage.Kotlin, "    val name: String = \"unit circle\"", "String"));
        Assert.Equal(
            TokenKind.StringLiteral,
            Tok.KindOf(CodeLanguage.Kotlin, "    val name: String = \"unit circle\"", "\"unit circle\"")
        );
        Assert.Equal(TokenKind.Number, Tok.KindOf(CodeLanguage.Kotlin, "    val count: Int = 0xFF", "0xFF"));
        Assert.Equal(
            TokenKind.ControlKeyword,
            Tok.KindOf(CodeLanguage.Kotlin, "        return PI * radius * radius / factor", "return")
        );
        Assert.Equal(
            TokenKind.Comment,
            Tok.KindOf(CodeLanguage.Kotlin, "    // A single-line comment", "// A single-line comment")
        );
        Assert.Equal(TokenKind.Annotation, Tok.KindOf(CodeLanguage.Kotlin, "@JvmStatic", "@JvmStatic"));
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.Kotlin, "import kotlin.math.PI", "import"));
    }

    [Fact]
    public void Swift_Semantics()
    {
        Assert.Equal(
            TokenKind.Comment,
            Tok.KindOf(CodeLanguage.Swift, "// A simple banking model in Swift.", "// A simple banking model in Swift.")
        );
        Assert.Equal(
            TokenKind.DocComment,
            Tok.KindOf(CodeLanguage.Swift, "/// Represents a single account holder.", "/// Represents a single account holder.")
        );
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.Swift, "struct Account {", "struct"));
        Assert.Equal(TokenKind.Type, Tok.KindOf(CodeLanguage.Swift, "    let owner: String", "String"));
        Assert.Equal(TokenKind.Number, Tok.KindOf(CodeLanguage.Swift, "    let id: Int = 0x1F", "0x1F"));
        Assert.Equal(
            TokenKind.ControlKeyword,
            Tok.KindOf(CodeLanguage.Swift, "    guard amount > 0 else { return false }", "guard")
        );
        Assert.Equal(TokenKind.Constant, Tok.KindOf(CodeLanguage.Swift, "    guard amount > 0 else { return false }", "false"));
        Assert.Equal(TokenKind.Annotation, Tok.KindOf(CodeLanguage.Swift, "@discardableResult", "@discardableResult"));
        Assert.Equal(
            TokenKind.Function,
            Tok.KindOf(CodeLanguage.Swift, "    mutating func deposit(_ amount: Double) -> Bool {", "deposit")
        );
        Assert.Equal(TokenKind.Preprocessor, Tok.KindOf(CodeLanguage.Swift, "#if DEBUG", "#if"));
        Assert.Equal(TokenKind.Operator, Tok.KindOf(CodeLanguage.Swift, "        return 1...5", "..."));
    }

    [Fact]
    public void Php_Semantics()
    {
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.Php, "final class Greeter", "final"));
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.Php, "final class Greeter", "class"));
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.Php, "public function greet()", "function"));
        Assert.Equal(TokenKind.ControlKeyword, Tok.KindOf(CodeLanguage.Php, "return $greeting;", "return"));
        Assert.Equal(TokenKind.Type, Tok.KindOf(CodeLanguage.Php, "function greet(string $name)", "string"));
        Assert.Equal(TokenKind.Variable, Tok.KindOf(CodeLanguage.Php, "$count = 42;", "$count"));
        Assert.Equal(TokenKind.Number, Tok.KindOf(CodeLanguage.Php, "$count = 42;", "42"));
        Assert.Equal(TokenKind.StringLiteral, Tok.KindOf(CodeLanguage.Php, "$x = 'Hi';", "'Hi'"));
        Assert.Equal(TokenKind.Constant, Tok.KindOf(CodeLanguage.Php, "$ok = true;", "true"));
        Assert.Equal(TokenKind.Comment, Tok.KindOf(CodeLanguage.Php, "$x = 1; // note", "// note"));
        Assert.Equal(TokenKind.Comment, Tok.KindOf(CodeLanguage.Php, "$x = 1; # hash", "# hash"));
        Assert.Equal(TokenKind.Preprocessor, Tok.KindOf(CodeLanguage.Php, "<?php echo 1;", "<?php"));
    }

    [Fact]
    public void Ruby_Semantics()
    {
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.Ruby, "def greet(name)", "def"));
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.Ruby, "class Greeter", "class"));
        Assert.Equal(TokenKind.Type, Tok.KindOf(CodeLanguage.Ruby, "class Greeter", "Greeter"));
        Assert.Equal(TokenKind.ControlKeyword, Tok.KindOf(CodeLanguage.Ruby, "if count > 0", "if"));
        Assert.Equal(TokenKind.ControlKeyword, Tok.KindOf(CodeLanguage.Ruby, "return result", "return"));
        Assert.Equal(TokenKind.Constant, Tok.KindOf(CodeLanguage.Ruby, "flag = nil", "nil"));
        Assert.Equal(TokenKind.Number, Tok.KindOf(CodeLanguage.Ruby, "count = 42", "42"));
        Assert.Equal(TokenKind.StringLiteral, Tok.KindOf(CodeLanguage.Ruby, "msg = 'hello'", "'hello'"));
        Assert.Equal(TokenKind.Comment, Tok.KindOf(CodeLanguage.Ruby, "x = 1  # note", "# note"));
        Assert.Equal(TokenKind.Variable, Tok.KindOf(CodeLanguage.Ruby, "@name = name", "@name"));
    }

    [Fact]
    public void Dart_Semantics()
    {
        Assert.Equal(TokenKind.DocComment, Tok.KindOf(CodeLanguage.Dart, "/// A 2D point with an optional [label].", "///"));
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.Dart, "class Point {", "class"));
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.Dart, "  final double x, y;", "final"));
        Assert.Equal(TokenKind.Type, Tok.KindOf(CodeLanguage.Dart, "  final double x, y;", "double"));
        Assert.Equal(TokenKind.Type, Tok.KindOf(CodeLanguage.Dart, "  final String label;", "String"));
        Assert.Equal(TokenKind.Annotation, Tok.KindOf(CodeLanguage.Dart, "@immutable", "@immutable"));
        Assert.Equal(TokenKind.ControlKeyword, Tok.KindOf(CodeLanguage.Dart, "    return Point(hex);", "return"));
        Assert.Equal(TokenKind.Number, Tok.KindOf(CodeLanguage.Dart, "    final hex = 0xFF;", "0xFF"));
        Assert.Equal(TokenKind.StringLiteral, Tok.KindOf(CodeLanguage.Dart, "import 'dart:math' as math;", "'dart:math'"));
        Assert.Equal(TokenKind.Constant, Tok.KindOf(CodeLanguage.Dart, "  var ok = true;", "true"));
    }

    [Fact]
    public void Markdown_Semantics()
    {
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.Markdown, "# Title", "# Title"));
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.Markdown, "## Sub heading", "## Sub heading"));
        Assert.Equal(TokenKind.Type, Tok.KindOf(CodeLanguage.Markdown, "This is **bold** text", "**bold**"));
        Assert.Equal(TokenKind.Type, Tok.KindOf(CodeLanguage.Markdown, "An _italic_ word", "_italic_"));
        Assert.Equal(TokenKind.StringLiteral, Tok.KindOf(CodeLanguage.Markdown, "Use `code` here", "`code`"));
        Assert.Equal(TokenKind.Comment, Tok.KindOf(CodeLanguage.Markdown, "> a quote", "> a quote"));
        Assert.Equal(TokenKind.Punctuation, Tok.KindOf(CodeLanguage.Markdown, "1. Step one", "1."));
        Assert.Equal(TokenKind.Property, Tok.KindOf(CodeLanguage.Markdown, "See [docs](http://x) now", "[docs]"));
        Assert.Equal(TokenKind.StringLiteral, Tok.KindOf(CodeLanguage.Markdown, "See [docs](http://x) now", "(http://x)"));
        Assert.Equal(TokenKind.Comment, Tok.KindOf(CodeLanguage.Markdown, "text <!-- note --> more", "<!-- note -->"));
    }

    [Fact]
    public void Toml_Semantics()
    {
        Assert.Equal(TokenKind.Comment, Tok.KindOf(CodeLanguage.Toml, "# service configuration", "# service configuration"));
        Assert.Equal(TokenKind.Tag, Tok.KindOf(CodeLanguage.Toml, "[server.http]", "server.http"));
        Assert.Equal(TokenKind.Tag, Tok.KindOf(CodeLanguage.Toml, "[[products]]", "products"));
        Assert.Equal(TokenKind.Property, Tok.KindOf(CodeLanguage.Toml, "title = \"Edge Gateway\"", "title"));
        Assert.Equal(TokenKind.Operator, Tok.KindOf(CodeLanguage.Toml, "title = \"Edge Gateway\"", "="));
        Assert.Equal(TokenKind.StringLiteral, Tok.KindOf(CodeLanguage.Toml, "title = \"Edge Gateway\"", "\"Edge Gateway\""));
        Assert.Equal(TokenKind.Number, Tok.KindOf(CodeLanguage.Toml, "port = 8080", "8080"));
        Assert.Equal(TokenKind.Number, Tok.KindOf(CodeLanguage.Toml, "mask = 0xDEAD_BEEF", "0xDEAD_BEEF"));
        Assert.Equal(TokenKind.Constant, Tok.KindOf(CodeLanguage.Toml, "enabled = true", "true"));
        Assert.Equal(TokenKind.Constant, Tok.KindOf(CodeLanguage.Toml, "secure = false", "false"));
    }

    [Fact]
    public void Dockerfile_Semantics()
    {
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.Dockerfile, "FROM node:20-alpine AS build", "FROM"));
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.Dockerfile, "FROM node:20-alpine AS build", "AS"));
        Assert.Equal(
            TokenKind.Comment,
            Tok.KindOf(CodeLanguage.Dockerfile, "# syntax=docker/dockerfile:1", "# syntax=docker/dockerfile:1")
        );
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.Dockerfile, "ENV NODE_ENV=\"production\" PORT=8080", "ENV"));
        Assert.Equal(
            TokenKind.StringLiteral,
            Tok.KindOf(CodeLanguage.Dockerfile, "ENV NODE_ENV=\"production\" PORT=8080", "\"production\"")
        );
        Assert.Equal(TokenKind.Number, Tok.KindOf(CodeLanguage.Dockerfile, "EXPOSE 8080", "8080"));
        Assert.Equal(TokenKind.Variable, Tok.KindOf(CodeLanguage.Dockerfile, "RUN echo ${PORT}", "${PORT}"));
        Assert.Equal(TokenKind.Variable, Tok.KindOf(CodeLanguage.Dockerfile, "RUN echo $HOME", "$HOME"));
        Assert.Equal(
            TokenKind.StringLiteral,
            Tok.KindOf(CodeLanguage.Dockerfile, "ENTRYPOINT [\"node\", \"server.js\"]", "\"node\"")
        );
        Assert.Equal(
            TokenKind.Keyword,
            Tok.KindOf(CodeLanguage.Dockerfile, "HEALTHCHECK --interval=30s CMD curl", "HEALTHCHECK")
        );
    }

    [Fact]
    public void Ini_Semantics()
    {
        Assert.Equal(
            TokenKind.Comment,
            Tok.KindOf(CodeLanguage.Ini, "; Application configuration", "; Application configuration")
        );
        Assert.Equal(TokenKind.Comment, Tok.KindOf(CodeLanguage.Ini, "# Edit values", "# Edit values"));
        Assert.Equal(TokenKind.Tag, Tok.KindOf(CodeLanguage.Ini, "[database]", "database"));
        Assert.Equal(TokenKind.Punctuation, Tok.KindOf(CodeLanguage.Ini, "[database]", "["));
        Assert.Equal(TokenKind.Property, Tok.KindOf(CodeLanguage.Ini, "host = localhost", "host"));
        Assert.Equal(TokenKind.Operator, Tok.KindOf(CodeLanguage.Ini, "host = localhost", "="));
        Assert.Equal(TokenKind.Number, Tok.KindOf(CodeLanguage.Ini, "port = 5432", "5432"));
        Assert.Equal(TokenKind.StringLiteral, Tok.KindOf(CodeLanguage.Ini, "name = \"Ada Lovelace\"", "\"Ada Lovelace\""));
        Assert.Equal(TokenKind.Constant, Tok.KindOf(CodeLanguage.Ini, "enabled = true", "true"));
        Assert.Equal(TokenKind.Operator, Tok.KindOf(CodeLanguage.Ini, "level: debug", ":"));
        Assert.Equal(TokenKind.Constant, Tok.KindOf(CodeLanguage.Ini, "enabled = true ; on by default", "true"));
        Assert.Equal(TokenKind.Comment, Tok.KindOf(CodeLanguage.Ini, "enabled = true ; on by default", "; on by default"));
        Assert.Equal(TokenKind.Default, Tok.KindOf(CodeLanguage.Ini, "password = s3cr3t#1", "s3cr3t#1"));
        Assert.Equal(TokenKind.StringLiteral, Tok.KindOf(CodeLanguage.Ini, "msg = \"a ; b\"", "\"a ; b\""));
    }

    [Fact]
    public void GraphQl_Semantics()
    {
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.GraphQl, "type User implements Node {", "type"));
        Assert.Equal(TokenKind.ControlKeyword, Tok.KindOf(CodeLanguage.GraphQl, "type User implements Node {", "implements"));
        Assert.Equal(TokenKind.Type, Tok.KindOf(CodeLanguage.GraphQl, "type User implements Node {", "User"));
        Assert.Equal(TokenKind.Property, Tok.KindOf(CodeLanguage.GraphQl, "  name: String!", "name"));
        Assert.Equal(TokenKind.Type, Tok.KindOf(CodeLanguage.GraphQl, "  name: String!", "String"));
        Assert.Equal(
            TokenKind.Comment,
            Tok.KindOf(CodeLanguage.GraphQl, "# User schema and queries", "# User schema and queries")
        );
        Assert.Equal(TokenKind.Number, Tok.KindOf(CodeLanguage.GraphQl, "  posts(limit: Int = 10): [Post!]!", "10"));
        Assert.Equal(TokenKind.Constant, Tok.KindOf(CodeLanguage.GraphQl, "  active: Boolean = true", "true"));
        Assert.Equal(TokenKind.Variable, Tok.KindOf(CodeLanguage.GraphQl, "query GetUser($id: ID!) {", "$id"));
        Assert.Equal(TokenKind.Annotation, Tok.KindOf(CodeLanguage.GraphQl, "  user(id: ID!): User @deprecated", "@deprecated"));
        Assert.Equal(TokenKind.Function, Tok.KindOf(CodeLanguage.GraphQl, "  user(id: ID!): User @deprecated", "user"));
    }

    [Fact]
    public void FSharp_Semantics()
    {
        Assert.Equal(
            TokenKind.Keyword,
            Tok.KindOf(CodeLanguage.FSharp, "let summarize (values: float list) : Summary option =", "let")
        );
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.FSharp, "module Analytics.Stats", "module"));
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.FSharp, "open System", "open"));
        Assert.Equal(
            TokenKind.ControlKeyword,
            Tok.KindOf(CodeLanguage.FSharp, "match values |> List.filter Double.IsFinite with", "match")
        );
        Assert.Equal(
            TokenKind.Type,
            Tok.KindOf(CodeLanguage.FSharp, "let summarize (values: float list) : Summary option =", "float")
        );
        Assert.Equal(TokenKind.Type, Tok.KindOf(CodeLanguage.FSharp, "type Summary = { Count: int; Mean: float }", "Summary"));
        Assert.Equal(TokenKind.Constant, Tok.KindOf(CodeLanguage.FSharp, "| [] -> None", "None"));
        Assert.Equal(
            TokenKind.Comment,
            Tok.KindOf(CodeLanguage.FSharp, "// Build a summary, ignoring non-finite values.", "// Build a summary")
        );
        Assert.Equal(
            TokenKind.DocComment,
            Tok.KindOf(CodeLanguage.FSharp, "/// Computes statistics over a sequence of samples.", "/// Computes")
        );
        Assert.Equal(TokenKind.Annotation, Tok.KindOf(CodeLanguage.FSharp, "[<Struct>]", "[<Struct>]"));
        Assert.Equal(
            TokenKind.Operator,
            Tok.KindOf(CodeLanguage.FSharp, "match values |> List.filter Double.IsFinite with", "|>")
        );
        Assert.Equal(TokenKind.Number, Tok.KindOf(CodeLanguage.FSharp, "let n = 42", "42"));
    }

    [Fact]
    public void VisualBasic_Semantics()
    {
        Assert.Equal(TokenKind.Comment, Tok.KindOf(CodeLanguage.VisualBasic, "' a comment", "' a comment"));
        Assert.Equal(TokenKind.Comment, Tok.KindOf(CodeLanguage.VisualBasic, "REM old style comment", "REM old style comment"));
        Assert.Equal(TokenKind.DocComment, Tok.KindOf(CodeLanguage.VisualBasic, "''' <summary>doc</summary>", "<summary>"));
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.VisualBasic, "Dim count As Integer = 0", "Dim"));
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.VisualBasic, "Dim count As Integer = 0", "As"));
        Assert.Equal(TokenKind.ControlKeyword, Tok.KindOf(CodeLanguage.VisualBasic, "If x Then Return y", "Return"));
        Assert.Equal(TokenKind.Type, Tok.KindOf(CodeLanguage.VisualBasic, "Dim count As Integer = 0", "Integer"));
        Assert.Equal(TokenKind.Number, Tok.KindOf(CodeLanguage.VisualBasic, "Dim mask As Integer = &HFF", "&HFF"));
        Assert.Equal(TokenKind.StringLiteral, Tok.KindOf(CodeLanguage.VisualBasic, "Dim s As String = \"hi\"", "\"hi\""));
        Assert.Equal(TokenKind.Constant, Tok.KindOf(CodeLanguage.VisualBasic, "Dim ok As Boolean = True", "True"));
    }

    [Fact]
    public void PowerShell_Semantics()
    {
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.PowerShell, "function Get-Greeting {", "function"));
        Assert.Equal(TokenKind.Function, Tok.KindOf(CodeLanguage.PowerShell, "function Get-Greeting {", "Get-Greeting"));
        Assert.Equal(TokenKind.ControlKeyword, Tok.KindOf(CodeLanguage.PowerShell, "foreach ($n in $names) {", "foreach"));
        Assert.Equal(TokenKind.Variable, Tok.KindOf(CodeLanguage.PowerShell, "foreach ($n in $names) {", "$names"));
        Assert.Equal(TokenKind.Constant, Tok.KindOf(CodeLanguage.PowerShell, "    $ok = $true", "$true"));
        Assert.Equal(
            TokenKind.StringLiteral,
            Tok.KindOf(CodeLanguage.PowerShell, "    $msg = \"Hello, $name!\"", "\"Hello, $name!\"")
        );
        Assert.Equal(TokenKind.Number, Tok.KindOf(CodeLanguage.PowerShell, "    [int]$count = 42", "42"));
        Assert.Equal(TokenKind.Type, Tok.KindOf(CodeLanguage.PowerShell, "    [int]$count = 42", "int"));
        Assert.Equal(TokenKind.Operator, Tok.KindOf(CodeLanguage.PowerShell, "    if ($count -gt 0) {", "-gt"));
        Assert.Equal(TokenKind.Comment, Tok.KindOf(CodeLanguage.PowerShell, "    Write-Host $msg  # show it", "# show it"));
    }

    [Fact]
    public void Lua_Semantics()
    {
        Assert.Equal(TokenKind.Comment, Tok.KindOf(CodeLanguage.Lua, "-- Vector utility module.", "-- Vector utility module."));
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.Lua, "local Vector = {}", "local"));
        Assert.Equal(TokenKind.Keyword, Tok.KindOf(CodeLanguage.Lua, "function Vector.new(x, y)", "function"));
        Assert.Equal(TokenKind.ControlKeyword, Tok.KindOf(CodeLanguage.Lua, "if Vector ~= nil then", "if"));
        Assert.Equal(TokenKind.Constant, Tok.KindOf(CodeLanguage.Lua, "self.x = nil", "nil"));
        Assert.Equal(TokenKind.Constant, Tok.KindOf(CodeLanguage.Lua, "local ok = true", "true"));
        Assert.Equal(TokenKind.Number, Tok.KindOf(CodeLanguage.Lua, "self.x = 0x1F", "0x1F"));
        Assert.Equal(TokenKind.StringLiteral, Tok.KindOf(CodeLanguage.Lua, "local s = 'hi'", "'hi'"));
        Assert.Equal(TokenKind.Function, Tok.KindOf(CodeLanguage.Lua, "self.x = tonumber(x)", "tonumber"));
        Assert.Equal(TokenKind.Operator, Tok.KindOf(CodeLanguage.Lua, "local z = a .. b", ".."));
    }
}
