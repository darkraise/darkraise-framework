namespace Darkraise.Win32UIDemo.Demos;

internal static partial class WebViewDemos
{
    private const string RightToLeftCode = """
        // dir="rtl" on the page or on a part of it: lines, lists, tables and controls begin at the right.
        var view = View.WebView().Height(420).Build();
        view.LoadHtml(html, baseDirectory);
        """;

    private const string RightToLeftPage = """
        <!DOCTYPE html>
        <html dir="rtl" lang="ar"><head><style>
          body { font: 18px/1.6 Arial, sans-serif; margin: 0; padding: 12px 20px; background: #fff; color: #1c1d20; }
          p, ul, details { margin: 0 0 8px; } b { color: #c0392b; } u { text-decoration-thickness: 2px; }
          .shade { text-shadow: 2px 2px 3px rgb(0 0 0 / .5); } .faint { color: rgb(20 60 200 / .5); font-size: 30px; }
          .wide { letter-spacing: 4px; } td { border: 1px solid #999; padding: 2px 10px; }
          @media (prefers-color-scheme: dark) { body { background: #1e1f22; color: #e3e3e3; } .faint { color: rgb(150 185 255 / .5); } }
        </style></head>
        <body>
          <p>مرحبا بالعالم: <u>Windows 11</u> يعرض النص (من اليمين) بعدد 1234 و[قوسين].</p>
          <p>كلمة مقسومة: مد<b>رس</b>ة، س<b>ل</b>ام، والكلمة كاملة: مدرسة، سلام.</p>
          <p lang="he">שלום עולם (abc) 50% — <span class="wide">מרווח wide</span> <span class="shade">צל</span></p>
          <p class="faint">لا إله بَيْتٌ</p>
          <p dir="ltr">From the left: abc (שלום 12) def, then سلام.</p>
          <ul><li>أول</li><li>ثان</li></ul>
          <details><summary>مغلق</summary>x</details>
          <table><tr><td>١</td><td>two</td><td>שלוש</td></tr></table>
          <p><input type="range" value="30"> <progress value=".3"></progress> <meter value=".6"></meter>
             <select><option>خيار</option></select> <input value="نص abc"></p>
        </body></html>
        """;
}
