namespace Darkraise.Win32UIDemo.Demos;

internal static partial class WebViewDemos
{
    private const string EffectsCode = """
        // Transitions and @keyframes run on the frame clock; a capture or a reader who wants none turns them off.
        var view = View.WebView().Height(380).Build();
        view.RunsAnimations = animate.IsChecked;
        view.LoadHtml(html, baseDirectory);
        """;

    private const string EffectsPage = """
        <!DOCTYPE html>
        <html><head><style>
          body { font: 14px/1.4 "Segoe UI", sans-serif; margin: 0; padding: 0 20px 20px; background: #f4f5f7; color: #1c1d20; }
          header { position: sticky; top: 0; margin: 0 -20px 14px; padding: 12px 20px; background: rgb(255 255 255 / .55);
                   backdrop-filter: blur(8px) saturate(1.6); z-index: 2; font-weight: 600; }
          .row { display: grid; grid-template-columns: repeat(6, 1fr); gap: 12px; margin-bottom: 16px; }
          .tile { height: 72px; border-radius: 8px; background: linear-gradient(120deg, #ff6a3d, #7a3cff 60%, #19c3ff);
                  color: #fff; padding: 8px; font-size: 12px; box-sizing: border-box; transition: filter .3s, transform .3s; }
          .tile:hover { transform: translateY(-3px); filter: brightness(1.2); }
          .blur { filter: blur(3px); } .grey { filter: grayscale(1); } .sepia { filter: sepia(1) contrast(1.2); }
          .hue { filter: hue-rotate(120deg); } .invert { filter: invert(1); }
          .shadow { filter: drop-shadow(6px 6px 4px rgb(0 0 0 / .5)); transform: rotate(6deg); }
          .blend { position: relative; isolation: isolate; }
          .blend i { position: absolute; inset: 14px 14px 14px 50%; background: #ffb300; }
          .fade { mask-image: linear-gradient(90deg, #000 40%, transparent); }
          .spots { mask: radial-gradient(circle, #000 60%, transparent 62%) 0 0 / 18px 18px; }
          .ring { border: 6px solid transparent; mask: linear-gradient(#000 0 0) content-box exclude, linear-gradient(#000 0 0); }
          .spin { width: 28px; height: 28px; margin: 14px; border: 4px solid #c9ccd3; border-top-color: #7a3cff; border-radius: 50%;
                  animation: turn 1s linear infinite; }
          .pulse { animation: pulse 1.6s ease-in-out infinite alternate; }
          @keyframes turn { to { transform: rotate(1turn); } }
          @keyframes pulse { from { filter: none; opacity: 1; } to { filter: saturate(0) blur(1px); opacity: .6; } }
          @media (prefers-color-scheme: dark) { body { background: #1e1f22; color: #e3e3e3; }
            header { background: rgb(30 31 34 / .55); } }
        </style></head>
        <body>
          <header>Effects: scroll, and the tiles blur under this bar</header>
          <div class="row">
            <div class="tile">plain</div><div class="tile blur">blur</div><div class="tile grey">grayscale</div>
            <div class="tile sepia">sepia</div><div class="tile hue">hue-rotate</div><div class="tile invert">invert</div>
          </div>
          <div class="row">
            <div class="tile blend">multiply<i style="mix-blend-mode: multiply"></i></div>
            <div class="tile blend">screen<i style="mix-blend-mode: screen"></i></div>
            <div class="tile blend">overlay<i style="mix-blend-mode: overlay"></i></div>
            <div class="tile blend">difference<i style="mix-blend-mode: difference"></i></div>
            <div class="tile blend">hue<i style="mix-blend-mode: hue"></i></div>
            <div class="tile blend">luminosity<i style="mix-blend-mode: luminosity"></i></div>
          </div>
          <div class="row">
            <div class="tile fade">mask: a fade</div><div class="tile spots">mask: repeated</div><div class="tile ring"></div>
            <div class="tile shadow">drop-shadow</div><div class="tile pulse">animation</div><div class="spin"></div>
          </div>
          <svg width="100%" height="130" viewBox="0 0 600 130">
            <defs>
              <marker id="arrow" viewBox="0 0 10 10" refX="9" refY="5" markerWidth="7" markerHeight="7" orient="auto-start-reverse">
                <path d="M0 0L10 5L0 10z" fill="context-stroke" /></marker>
              <pattern id="hatch" width="8" height="8" patternUnits="userSpaceOnUse" patternTransform="rotate(45)">
                <rect width="8" height="8" fill="#e8e2ff" /><path d="M0 0V8" stroke="#7a3cff" stroke-width="4" /></pattern>
              <pattern id="dots" width="12" height="12" patternUnits="userSpaceOnUse"><circle cx="6" cy="6" r="3" fill="#ff6a3d" /></pattern>
            </defs>
            <path d="M20 100C80 10 160 10 210 90" fill="none" stroke="#19a3d9" stroke-width="3" marker-start="url(#arrow)" marker-end="url(#arrow)" />
            <rect x="250" y="20" width="130" height="90" rx="8" fill="url(#hatch)" stroke="#7a3cff" />
            <circle cx="470" cy="65" r="48" fill="url(#dots)" stroke="#ff6a3d" />
          </svg>
        </body></html>
        """;
}
