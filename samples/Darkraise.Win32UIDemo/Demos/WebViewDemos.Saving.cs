namespace Darkraise.Win32UIDemo.Demos;

internal static partial class WebViewDemos
{
    private const string SavingCode = """
        // The page makes a file and clicks a link with a download attribute; the view asks where to save it.
        // Only just after a click or a key press, one file for each, and the page never learns what became of it.
        var view = View.WebView().Height(260).Build();
        view.LoadHtml(html, baseDirectory);
        // In the page:
        //   const a = document.createElement("a");
        //   a.href = URL.createObjectURL(new Blob([csv], { type: "text/csv" }));
        //   a.download = "review.csv";
        //   a.click();
        //   URL.revokeObjectURL(a.href);
        """;

    private const string SavingPage = """
        <!DOCTYPE html>
        <html><head><style>
          body { font: 15px/1.5 "Segoe UI", sans-serif; margin: 16px 20px; }
          form { display: grid; grid-template-columns: max-content minmax(0, 28ch); gap: 8px 12px; align-items: center; }
          input, select { font: inherit; padding: 3px 6px; }
          .row { grid-column: 1 / -1; display: flex; gap: 12px; align-items: center; margin-top: 6px; }
          button { font: inherit; padding: 5px 14px; }
          @media (prefers-color-scheme: dark) { body { background: #1e1f22; color: #e3e3e3; } a { color: #7cb7ff; } }
        </style></head>
        <body>
          <form id="review">
            <label for="shot">Shot</label><input id="shot" name="shot" value="fog-pass-03">
            <label for="verdict">Verdict</label>
            <select id="verdict" name="verdict"><option>Approved<option>Needs changes</select>
            <label for="note">Note</label><input id="note" name="note" value="Softer edges, please">
            <div class="row">
              <button type="button" id="csv">Save as CSV</button>
              <button type="button" id="json">Save as JSON</button>
              <a download="checklist.txt" href="data:text/plain,Fog%0AShadows%0AGrain%0A">Save the checklist</a>
            </div>
          </form>
          <script>
            const save = (text, type, name) => {
              const link = document.createElement("a");
              link.href = URL.createObjectURL(new Blob([text], { type }));
              link.download = name;
              link.click();
              URL.revokeObjectURL(link.href);
            };
            const review = () => [...new FormData(document.getElementById("review"))];
            const quoted = text => `"${text.replaceAll('"', '""')}"`;
            document.getElementById("csv").onclick = () =>
              save(review().map(pair => pair.map(quoted).join(",")).join("\r\n"), "text/csv", "review.csv");
            document.getElementById("json").onclick = () =>
              save(JSON.stringify(Object.fromEntries(review()), null, 2), "application/json", "review.json");
          </script>
        </body></html>
        """;
}
