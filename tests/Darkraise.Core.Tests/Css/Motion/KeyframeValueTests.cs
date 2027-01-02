using System.Globalization;
using Darkraise.Tests.Web.Bindings;

namespace Darkraise.Tests.Css.Motion;

// What an animation shows at a time, which a negative delay and a paused state hold still: Chrome 150's computed values.
[Trait("Category", "Webview")]
public sealed class KeyframeValueTests
{
    [Theory]
    [InlineData("from{filter:none}to{filter:blur(10px)}", "1s linear -.4s paused", "filter", "blur(4px)")]
    [InlineData("from{filter:blur(10px)}to{filter:none}", "1s linear -.4s paused", "filter", "blur(6px)")]
    [InlineData("from{filter:brightness(50%)}to{filter:none}", "1s linear -.4s paused", "filter", "brightness(0.7)")]
    [InlineData("from{filter:none}to{filter:opacity(.5)}", "1s linear -.4s paused", "filter", "opacity(0.8)")]
    [InlineData(
        "from{filter:none}to{filter:drop-shadow(10px 10px 10px red)}",
        "1s linear -.4s paused",
        "filter",
        "drop-shadow(rgba(255, 0, 0, 0.4) 4px 4px 4px)"
    )]
    [InlineData(
        "from{filter:blur(10px)}to{filter:blur(20px) contrast(3)}",
        "1s linear -.4s paused",
        "filter",
        "blur(14px) contrast(1.8)"
    )]
    [InlineData(
        "from{filter:blur(10px) grayscale(1)}to{filter:blur(20px)}",
        "1s linear -.4s paused",
        "filter",
        "blur(14px) grayscale(0.6)"
    )]
    [InlineData("from{filter:blur(10px)}to{filter:contrast(2)}", "1s linear -.4s paused", "filter", "blur(10px)")]
    [InlineData("from{filter:none}to{filter:hue-rotate(90deg)}", "1s linear -.4s paused", "filter", "hue-rotate(36deg)")]
    [InlineData("from{filter:blur(1px)}to{filter:blur(20px)}", "1s cubic-bezier(.5,-3,.5,4) -.2s paused", "filter", "blur(0px)")]
    [InlineData("from{filter:brightness()}to{filter:brightness(3)}", "1s linear -.4s paused", "filter", "brightness(1.8)")]
    [InlineData(
        "from{filter:drop-shadow(0 0 0 blue)}to{filter:drop-shadow(10px 10px 10px red)}",
        "1s linear -.4s paused",
        "filter",
        "drop-shadow(rgb(102, 0, 153) 4px 4px 4px)"
    )]
    [InlineData(
        "from{filter:none}to{filter:invert(1) sepia(1) saturate(3)}",
        "1s linear -.4s paused",
        "filter",
        "invert(0.4) sepia(0.4) saturate(1.8)"
    )]
    [InlineData(
        "from{filter:grayscale(.9)}to{filter:grayscale(1)}",
        "1s cubic-bezier(.5,-3,.5,4) -.8s paused",
        "filter",
        "grayscale(1)"
    )]
    [InlineData("from{opacity:0}to{opacity:1}", "1s linear -.3s paused", "opacity", "0.3")]
    [InlineData("from{opacity:0}to{opacity:1}", "1s -.3s paused", "opacity", "0.513315")]
    [InlineData("from{opacity:0}to{opacity:1}", "1s ease-in -.3s paused", "opacity", "0.129577")]
    [InlineData("from{opacity:0}to{opacity:1}", "1s ease-in-out -.6s paused", "opacity", "0.668116")]
    [InlineData("from{left:0px}to{left:100px}", "1s cubic-bezier(.3,1.8,.6,-.5) -.3s paused", "left", "72.6518px")]
    [InlineData("from{width:0px}to{width:100px}", "1s cubic-bezier(.3,-2,.6,-.5) -.3s paused", "width", "0px")]
    [InlineData("from{left:0px}to{left:100px}", "1s steps(4) -.3s paused", "left", "25px")]
    [InlineData("from{left:0px}to{left:100px}", "1s steps(4,jump-start) -.3s paused", "left", "50px")]
    [InlineData("from{left:0px}to{left:100px}", "1s steps(4,jump-none) -.3s paused", "left", "33.3333px")]
    [InlineData("from{left:0px}to{left:100px}", "1s steps(4,jump-both) -.3s paused", "left", "40px")]
    [InlineData("from{left:0px}to{left:100px}", "1s step-start -.3s paused", "left", "100px")]
    [InlineData(
        "from{-webkit-line-clamp:1}to{-webkit-line-clamp:3}",
        "1s cubic-bezier(.5,-3,.5,4) -.2s paused",
        "-webkit-line-clamp",
        "1"
    )]
    [InlineData("from{grid-row-start:1}to{grid-row-start:4}", "1s cubic-bezier(.5,-3,.5,4) -.2s paused", "grid-row-start", "1")]
    [InlineData("from{grid-row-start:span 1}to{grid-row-start:span 3}", "1s linear -.4s paused", "grid-row-start", "span 1")]
    [InlineData("from{counter-reset:a 1}to{counter-reset:a 5}", "1s linear -.4s paused", "counter-reset", "a 1")]
    [InlineData(
        "from{grid-template-columns:repeat(2,10px)}to{grid-template-columns:repeat(3,10px)}",
        "1s linear -.4s paused",
        "grid-template-columns",
        "repeat(2, 10px)"
    )]
    [InlineData(
        "from{background-size:10px 10px}to{background-size:20px 30px}",
        "1s cubic-bezier(.5,-3,.5,4) -.2s paused",
        "background-size",
        "2.51465px 0px"
    )]
    [InlineData(
        "from{border-top-left-radius:0}to{border-top-left-radius:10px}",
        "1s cubic-bezier(.5,-3,.5,4) -.2s paused",
        "border-top-left-radius",
        "0px"
    )]
    [InlineData("from{aspect-ratio:1/1}to{aspect-ratio:2/1}", "1s linear -.4s paused", "aspect-ratio", "1.31951 / 1")]
    [InlineData(
        "from{aspect-ratio:auto 1/1}to{aspect-ratio:auto 2/1}",
        "1s cubic-bezier(.5,-3,.5,4) -.2s paused",
        "aspect-ratio",
        "auto 0.595208 / 1"
    )]
    [InlineData(
        "from{clip-path:inset(0)}to{clip-path:inset(10px round 4px)}",
        "1s linear -.4s paused",
        "clip-path",
        "inset(4px round 1.6px)"
    )]
    [InlineData(
        "from{clip-path:polygon(0 0,10px 0,10px 100%)}to{clip-path:polygon(0 0,20px 0,100% 50%)}",
        "1s linear -.4s paused",
        "clip-path",
        "polygon(0px 0px, 14px 0px, calc(40% + 6px) 80%)"
    )]
    [InlineData(
        "from{clip-path:circle(10px)}to{clip-path:circle(20px at 0 0)}",
        "1s linear -.4s paused",
        "clip-path",
        "circle(14px at 30% 30%)"
    )]
    [InlineData(
        "from{clip-path:polygon(0 0,10px 0,10px 9px)}to{clip-path:polygon(0 0,20px 0)}",
        "1s linear -.4s paused",
        "clip-path",
        "polygon(0px 0px, 10px 0px, 10px 9px)"
    )]
    [InlineData("from{left:0}to{left:100px}", "1s step-start 1s both paused", "left", "0px")]
    [InlineData("from{left:0}to{left:100px}", "1s step-start 1s reverse both paused", "left", "100px")]
    [InlineData("from{left:0}to{left:100px}", "1s step-end -1s reverse both paused", "left", "0px")]
    [InlineData("from{left:0px}to{left:100px}", "1s linear(0, 0.9 25%, 0.2 75%, 1) -.3s paused", "left", "83px")]
    [InlineData("from{left:0px}to{left:100px}", "1s linear(0, 1, 0.5) -.7s paused", "left", "80px")]
    [InlineData("from{left:0px}to{left:100px}", "1s linear -1.3s 2 alternate paused", "left", "70px")]
    [InlineData("from{left:0px}to{left:100px}", "1s linear -.3s reverse paused", "left", "70px")]
    [InlineData("from{left:0px}to{left:100px}", "1s ease-in -.3s reverse paused", "left", "55.4814px")]
    [InlineData("from{left:0px}to{left:100px}", "1s linear -5s 1.5 forwards paused", "left", "50px")]
    [InlineData("from{left:0px}to{left:100px}", "1s linear -5s paused", "left", "8px")]
    [InlineData("from{left:10px}to{left:100px}", "1s linear 5s paused", "left", "8px")]
    [InlineData("from{left:10px}to{left:100px}", "1s linear 5s both paused", "left", "10px")]
    [InlineData("from{left:10px}to{left:100px}", "0s forwards paused", "left", "100px")]
    [InlineData("50%{left:100px}", "1s linear -.25s paused", "left", "100px")]
    [InlineData(
        "from{left:0;animation-timing-function:steps(2)}50%{left:100px}to{left:0}",
        "1s linear -.3s paused",
        "left",
        "50px"
    )]
    [InlineData(
        "from{left:0}50%{left:100px;animation-timing-function:step-end}to{left:0}",
        "1s linear -.8s paused",
        "left",
        "100px"
    )]
    [InlineData("from{left:0;top:5px}50%{left:100px}to{left:0;top:15px}", "1s linear -.5s paused", "top", "10px")]
    [InlineData("from{color:red}to{color:blue}", "1s linear -.25s paused", "color", "rgb(191, 0, 64)")]
    [InlineData(
        "from{background-color:rgba(255,0,0,0)}to{background-color:rgb(0,0,255)}",
        "1s linear -.25s paused",
        "background-color",
        "rgba(0, 0, 255, 0.25)"
    )]
    [InlineData(
        "from{border-left:0 solid red}to{border-left:10px solid currentcolor}",
        "1s linear -.25s paused",
        "border-left-width",
        "2px"
    )]
    [InlineData(
        "from{border-left-color:red}to{border-left-color:currentcolor}",
        "1s linear -.25s paused",
        "border-left-color",
        "rgb(191, 25, 0)"
    )]
    [InlineData("from{margin-inline-start:0}to{margin-inline-start:100px}", "10s linear -5s paused", "margin-left", "50px")]
    [InlineData(
        "from{margin-inline-start:0;margin-left:40px}to{margin-inline-start:100px}",
        "10s linear -5s paused",
        "margin-left",
        "70px"
    )]
    [InlineData(
        "from{direction:rtl;margin-inline-start:0}to{direction:rtl;margin-inline-start:100px}",
        "10s linear -5s paused",
        "margin-left",
        "50px"
    )]
    [InlineData("from{width:10px}to{width:50%}", "1s linear -.5s paused", "width", "205px")]
    [InlineData("from{left:10px}to{left:50%}", "1s linear -.5s paused", "left", "205px")]
    [InlineData("from{width:auto}to{width:50px}", "1s linear -.6s paused", "width", "50px")]
    [InlineData("from{padding-left:1em}to{padding-left:3em}", "1s linear -.5s paused", "padding-left", "32px")]
    [InlineData("from{font-size:10px}to{font-size:20px}", "1s linear -.5s paused", "padding-top", "30px")]
    [InlineData(
        "from{transform:translateX(0)}to{transform:translateX(100px)}",
        "1s linear -.25s paused",
        "transform",
        "matrix(1, 0, 0, 1, 25, 0)"
    )]
    [InlineData(
        "from{transform:none}to{transform:rotate(360deg)}",
        "1s linear -.25s paused",
        "transform",
        "matrix(0, 1, -1, 0, 0, 0)"
    )]
    [InlineData(
        "from{transform:none}to{transform:translate(50%,10px) scale(2)}",
        "1s linear -.5s paused",
        "transform",
        "matrix(1.5, 0, 0, 1.5, 0, 5)"
    )]
    [InlineData(
        "from{transform:rotate(90deg)}to{transform:translateX(100px)}",
        "1s linear -.5s paused",
        "transform",
        "matrix(0.707107, 0.707107, -0.707107, 0.707107, 50, 0)"
    )]
    [InlineData(
        "from{transform:scale(2)}to{transform:rotate(90deg) translateX(20px)}",
        "1s linear -.25s paused",
        "transform",
        "matrix(1.61679, 0.669696, -0.669696, 1.61679, 0, 5)"
    )]
    [InlineData(
        "from{transform:translateX(10px) rotate(0deg)}to{transform:translateX(20px) scale(3)}",
        "1s linear -.5s paused",
        "transform",
        "matrix(2, 0, 0, 2, 15, 0)"
    )]
    [InlineData(
        "from{transform:skewX(10deg)}to{transform:skewX(30deg)}",
        "1s linear -.5s paused",
        "transform",
        "matrix(1, 0, 0.36397, 1, 0, 0)"
    )]
    [InlineData(
        "from{transform:matrix(1,0,0,1,0,0)}to{transform:matrix(0,1,-1,0,40,20)}",
        "1s linear -.5s paused",
        "transform",
        "matrix(0.707107, 0.707107, -0.707107, 0.707107, 20, 10)"
    )]
    [InlineData(
        "from{transform:translate(10px)}to{transform:translateY(20px)}",
        "1s linear -.5s paused",
        "transform",
        "matrix(1, 0, 0, 1, 5, 10)"
    )]
    [InlineData(
        "from{transform:scaleX(-1)}to{transform:rotate(90deg)}",
        "1s linear -.5s paused",
        "transform",
        "matrix(0, 0, -0.707107, 0.707107, 0, 0)"
    )]
    [InlineData("from{translate:none}to{translate:100px 40px}", "1s linear -.25s paused", "translate", "25px 10px")]
    [InlineData("from{scale:none}to{scale:2}", "1s linear -.25s paused", "scale", "1.25")]
    [InlineData("from{rotate:none}to{rotate:90deg}", "1s linear -.25s paused", "rotate", "22.5deg")]
    [InlineData(
        "from{box-shadow:0 0 0 0 red}to{box-shadow:0 10px 20px 4px blue}",
        "1s linear -.5s paused",
        "box-shadow",
        "rgb(128, 0, 128) 0px 5px 10px 2px"
    )]
    [InlineData(
        "from{box-shadow:none}to{box-shadow:0 10px 20px rgb(0 0 0 / .4)}",
        "1s linear -.5s paused",
        "box-shadow",
        "rgba(0, 0, 0, 0.2) 0px 5px 10px 0px"
    )]
    [InlineData(
        "from{box-shadow:inset 0 0 1px red}to{box-shadow:0 10px 20px blue}",
        "1s linear -.6s paused",
        "box-shadow",
        "rgb(0, 0, 255) 0px 10px 20px 0px"
    )]
    [InlineData(
        "from{text-shadow:0 0 0 red}to{text-shadow:4px 4px 4px red}",
        "1s linear -.5s paused",
        "text-shadow",
        "rgb(255, 0, 0) 2px 2px 2px"
    )]
    [InlineData("from{visibility:hidden}to{visibility:visible}", "1s linear -.1s paused", "visibility", "visible")]
    [InlineData("from{visibility:visible}to{visibility:hidden}", "1s linear -.9s paused", "visibility", "visible")]
    [InlineData("from{display:none}to{display:block}", "1s linear -.1s paused", "display", "block")]
    [InlineData("from{z-index:0}to{z-index:5}", "1s linear -.5s paused", "z-index", "3")]
    [InlineData("from{font-weight:400}to{font-weight:700}", "1s linear -.5s paused", "font-weight", "550")]
    [InlineData("from{line-height:1}to{line-height:2}", "1s linear -.5s paused", "line-height", "24px")]
    [InlineData("from{line-height:10px}to{line-height:2}", "1s linear -.6s paused", "line-height", "32px")]
    [InlineData(
        "from{clip-path:inset(0)}to{clip-path:inset(10px 20px)}",
        "1s linear -.5s paused",
        "clip-path",
        "inset(5px 10px)"
    )]
    [InlineData(
        "from{background-position:0 0}to{background-position:200% 0}",
        "1s linear -.25s paused",
        "background-position-x",
        "50%"
    )]
    [InlineData(
        "from{background-size:0% 100%}to{background-size:100% 100%}",
        "1s linear -.25s paused",
        "background-size",
        "25% 100%"
    )]
    [InlineData("from{border-radius:0}to{border-radius:50%}", "1s linear -.25s paused", "border-top-left-radius", "12.5%")]
    [InlineData("from{gap:0}to{gap:10px}", "1s linear -.25s paused", "row-gap", "2.5px")]
    [InlineData("from{flex-grow:0}to{flex-grow:1}", "1s linear -.25s paused", "flex-grow", "0.25")]
    [InlineData("from{letter-spacing:normal}to{letter-spacing:4px}", "1s linear -.25s paused", "letter-spacing", "1px")]
    [InlineData("from{stroke-dashoffset:100}to{stroke-dashoffset:0}", "1s linear -.25s paused", "stroke-dashoffset", "75px")]
    [InlineData(
        "from{grid-template-rows:0fr}to{grid-template-rows:1fr}",
        "1s linear -.25s paused",
        "grid-template-rows",
        "0.25fr"
    )]
    [InlineData("from{margin-left:0}to{margin-left:-20px}", "1s linear -.25s paused", "margin-left", "-5px")]
    [InlineData("from{left:0 !important}to{left:100px}", "1s linear -.25s paused", "left", "8px")]
    [InlineData("from{--a:1;left:0}to{left:calc(100px + 10%)}", "1s linear -.5s paused", "left", "90px")]
    [InlineData("from{outline:0 solid red}to{outline:4px solid red}", "1s linear -.5s paused", "outline-width", "2px")]
    public void Values_between_keyframes_are_Chromes(string frames, string animation, string property, string expected)
    {
        using Scripted.Page page = Scripted.Open(
            $$"""
            <style>#t { position: absolute; padding-top: 2em; font-size: 16px; color: rgb(0, 100, 0); animation: k {{animation}} }
            @keyframes k { {{frames}} }</style><div style="width: 200px; height: 100px"><div id=t></div></div>
            """,
            animates: true
        );
        string actual = page.Eval($"getComputedStyle(t).getPropertyValue('{property}')");
        if (expected != actual)
            Assert.InRange(Pixels(actual), Pixels(expected) - LayoutUnit, Pixels(expected) + LayoutUnit);
    }

    // A box's place is laid out in 64ths of a pixel here.
    private const double LayoutUnit = 1.0 / 64;

    private static double Pixels(string text) => double.Parse(text.Replace("px", ""), CultureInfo.InvariantCulture);
}
