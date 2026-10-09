namespace Darkraise.Win32UI.Tests.CodeHighlighting;

using Darkraise.Win32UI.Controls.CodeHighlighting;

/// <summary>Representative real-world snippets per language, used to drive the invariant tests.</summary>
internal static class TokenizerSamples
{
    public static IEnumerable<(CodeLanguage Lang, string Code)> All =>
        [
            (CodeLanguage.CSharp, CSharp),
            (CodeLanguage.JavaScript, JavaScript),
            (CodeLanguage.TypeScript, TypeScript),
            (CodeLanguage.Json, Json),
            (CodeLanguage.Xml, Xml),
            (CodeLanguage.Html, Xml),
            (CodeLanguage.Sql, Sql),
            (CodeLanguage.Python, Python),
            (CodeLanguage.Css, Css),
            (CodeLanguage.Yaml, Yaml),
            (CodeLanguage.Bash, Bash),
            (CodeLanguage.SrScript, SrScript),
            (CodeLanguage.PlainText, "Just some plain text\nwith two lines."),
        ];

    public const string CSharp = """
        using System;
        using System.Linq;

        namespace Demo;

        /// <summary>Greets people by name.</summary>
        public sealed class Greeter(string name)
        {
            private const int MaxRetries = 3;
            private readonly string _verbatim = @"C:\temp\path";

            public string Greet(bool formal = false) =>
                formal ? $"Good day, {name}." : $"Hi {name}!";

            public static void Main()
            {
                var people = new[] { "Ada", 'X', 0xFF, 1_000, 3.14f };
                foreach (var p in people)
                    Console.WriteLine(p); // trailing comment
            }
        }
        """;

    public const string JavaScript = """
        // Debounce a function call.
        export function debounce(fn, delay = 200) {
          let timer = null;
          return (...args) => {
            clearTimeout(timer);
            timer = setTimeout(() => fn(...args), delay);
          };
        }

        const re = /^\d+$/g;
        const t = `value is ${1 + 2}`;
        log("hello", 'world', 42, true, null);
        """;

    public const string TypeScript = """
        interface User<T> {
          id: number;
          name: string;
          meta: Record<string, T>;
        }

        type Id = string | number;

        function find(users: User<unknown>[], id: Id): User<unknown> | undefined {
          return users.find((u) => u.id === id);
        }
        """;

    public const string Json = """
        {
          "name": "darkraise",
          "version": "1.0.0",
          "private": true,
          "count": 42,
          "tags": ["win32", "ui"],
          "nested": { "value": null }
        }
        """;

    public const string Xml = """
        <?xml version="1.0" encoding="utf-8"?>
        <!DOCTYPE note>
        <root attr="value" empty>
          <!-- a comment -->
          <item id="1">Text &amp; entity</item>
          <![CDATA[ raw <unparsed> data ]]>
        </root>
        """;

    public const string Sql = """
        -- Top customers
        SELECT c.id, c.name, SUM(o.total) AS revenue
        FROM customers AS c
        INNER JOIN orders o ON o.customer_id = c.id
        WHERE c.name LIKE 'A%' AND o.total > 100
        GROUP BY c.id
        ORDER BY revenue DESC;
        """;

    public const string Python = """
        from dataclasses import dataclass


        @dataclass
        class Point:
            x: float = 0.0

            def norm(self) -> float:
                return (self.x ** 2) ** 0.5


        if __name__ == "__main__":
            print(f"norm={Point(3).norm()}")  # f-string
        """;

    public const string Css = """
        :root {
          --accent: #4f46e5;
        }

        .card,
        #main > p {
          display: flex;
          padding: 16px;
          color: var(--accent);
        }

        @media (max-width: 600px) {
          .card { padding: 8px !important; }
        }
        """;

    public const string Yaml = """
        # CI config
        name: build
        on:
          push:
            branches: [main]
        jobs:
          build:
            runs-on: windows-latest
            env:
              FLAG: true
              COUNT: 3
            steps:
              - uses: actions/checkout@v4
              - run: dotnet build
        """;

    public const string Bash = """
        #!/usr/bin/env bash
        set -euo pipefail

        NAME="${1:-world}"
        COUNT=3

        for i in $(seq 1 "$COUNT"); do
          echo "Hello, ${NAME} (#$i)"   # greet
        done

        exit 0
        """;

    public const string SrScript = """
          // Создание оружия
          tdwd = InventNewCustomWeapon('nova', t_Weapon9);
          HardSkillsArr1 = newarray(6, 8);
          for (i = 0; i < 7; i = i + 1) HardSkillsArr0[i] = 0;
          if (!ShipIsTakeoff(Player())) {
            /* nested /* comment */ still open */
            DAnswer('exit~' + CT("Script.Mod.5"));
          }
          mask = 1AFh; flags = 1011b; ratio = 1.5e2;
        """;
}
