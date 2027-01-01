namespace Darkraise.Win32UIDemo.Demos;

internal static partial class WebViewDemos
{
    private const string FontsCode = """
        // A page brings its own fonts with @font-face: TrueType, OpenType, WOFF and WOFF2. The view reads and draws them
        // itself, so Windows never opens a font file of a page.
        var view = View.WebView().Height(430).Build();
        view.LoadHtml(html, baseDirectory: folderOfTheFonts);
        // In the page:
        //   @font-face { font-family: Headline; src: url(headline.woff2) }
        //   h1 { font-family: Headline, serif }
        """;

    // Each pair sets one text in the page's font and in the same font of the system, so that a difference shows.
    private const string FontsPage = """
        <!DOCTYPE html>
        <html><head><style>
          @font-face { font-family: Brought; src: url(georgia.ttf) }
          @font-face { font-family: Brought; font-weight: bold; src: url(georgiab.ttf) }
          @font-face { font-family: Brought; font-style: italic; src: url(georgiai.ttf) }
          body { font: 15px/1.5 "Segoe UI", sans-serif; margin: 12px 20px; }
          table { border-collapse: collapse; width: 100%; }
          th { text-align: left; font-weight: 600; padding: 0 12px 6px 0; }
          td { width: 50%; padding: 4px 12px 4px 0; vertical-align: top; }
          .own td:first-child { font-family: Brought; }
          .own td:last-child { font-family: Georgia; }
          .large { font-size: 32px; line-height: 1.2; }
          .small { font-size: 12px; }
          .shade { font-size: 24px; text-shadow: 2px 2px 3px #c2410c; }
          .line { text-decoration: underline; }
          @media (prefers-color-scheme: dark) { body { background: #1e1f22; color: #e3e3e3; } }
        </style></head>
        <body>
          <table class="own">
            <tr><th>Font of the page<th>The same font of Windows
            <tr class="large"><td>Roses in winter<td>Roses in winter
            <tr><td>Cut the stems back <b>once the frost</b> has <i>passed</i>.<td>Cut the stems back <b>once the frost</b> has <i>passed</i>.
            <tr class="small"><td>AV To fi 0123456789 àéîõü “quoted”<td>AV To fi 0123456789 àéîõü “quoted”
            <tr class="line"><td>gypsy quay, jolly<td>gypsy quay, jolly
            <tr class="shade"><td>Shadow<td>Shadow
          </table>
        </body></html>
        """;
}
