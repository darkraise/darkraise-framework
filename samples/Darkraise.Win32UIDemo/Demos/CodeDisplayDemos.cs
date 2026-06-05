namespace Darkraise.Win32UIDemo.Demos;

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
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };
        stack.Add(Section("Languages", Languages()));
        stack.Add(Section("Options", Options()));
        stack.Add(Section("Long file — vertical + horizontal scrolling (fixed 260px viewport)", LongFile()));
        stack.Add(Section("Selection + copy — click-drag to select, Ctrl+C to copy, button copies all", SelectionDemo()));
        stack.Add(
            Section(
                "Code editor — click to focus and type. Tab/Shift+Tab indent, Enter auto-indents, Ctrl+Z/Ctrl+Y undo/redo, "
                    + "Ctrl+X/C/V cut/copy/paste, Ctrl+/ toggle comment, Alt+↑/↓ move line, Shift+Alt+↓ duplicate, Ctrl+Shift+K delete line",
                EditableDemo()
            )
        );
        return stack;
    }

    private static Control Languages()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Md };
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
        return stack;
    }

    private static Control Options()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Md };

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
        var col = new LPC.Stack { Gap = LPC.StackGap.Sm };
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
