using System.Globalization;
using System.Text.RegularExpressions;

namespace Darkraise.Documents.Epub.Validation;

/// <summary>The elements and attributes of XHTML, as the HTML standard has them for EPUB 3 and XHTML 1.1 for EPUB 2.</summary>
internal static partial class HtmlGrammar
{
    internal const string Html = "http://www.w3.org/1999/xhtml";
    internal const string Svg = "http://www.w3.org/2000/svg";
    internal const string MathMl = "http://www.w3.org/1998/Math/MathML";
    internal const string Ops = "http://www.idpf.org/2007/ops";
    internal const string Xml = "http://www.w3.org/XML/1998/namespace";
    internal const string Ssml = "http://www.w3.org/2001/10/synthesis";
    internal const string Events = "http://www.w3.org/2001/xml-events";

    private static readonly Dictionary<string, string> s_prefixes = new(StringComparer.Ordinal)
    {
        [Html] = "",
        [Svg] = "svg",
        [MathMl] = "math",
        [Ops] = "epub",
        [Xml] = "xml",
        [Ssml] = "ssml",
        [Events] = "ev",
    };

    internal static readonly Grammar Epub3 = new(
        s_prefixes,
        """
        @metadata; base link meta noscript script style template title
        @phrasing; a abbr area audio b bdi bdo br button canvas cite code data datalist del dfn em embed i iframe img input ins kbd label link map mark math:math meta meter noscript object output picture progress q ruby s samp script select slot small span strong sub sup svg:svg template textarea time u var video wbr epub:switch
        @heading; h1 h2 h3 h4 h5 h6 hgroup
        @flow; @phrasing @heading address article aside blockquote details dialog div dl fieldset figure footer form header hr main menu nav ol p pre search section table ul epub:trigger
        @scripts; script template
        html; #order head! body!; manifest xmlns version epub:prefix
        head; base? link meta noscript script style template title? epub:switch epub:trigger; profile
        title; #text
        base; ; href target
        link; ; href rel media type hreflang sizes crossorigin=crossorigin integrity referrerpolicy as imagesrcset imagesizes color disabled=boolean blocking fetchpriority title rev
        meta; ; name content http-equiv charset=utf8 media scheme property
        style; #text; media type title blocking
        body; #text @flow; onafterprint
        article section nav aside header footer address main search; #text @flow
        h1 h2 h3 h4 h5 h6; #text @phrasing
        hgroup; p h1 h2 h3 h4 h5 h6 @scripts
        p pre; #text @phrasing
        hr br wbr; 
        blockquote; #text @flow; cite
        ol; li @scripts; reversed=boolean start=integer type=list-type
        ul; li @scripts
        menu; li @scripts; label
        li; #text @flow; value=integer
        dl; dt dd div @scripts
        dt dd; #text @flow
        figure; #text figcaption? @flow
        figcaption; #text @flow
        div; #text @flow dt dd
        a; #text #as-parent; href target download ping rel hreflang type referrerpolicy name rev
        em strong small s cite dfn abbr code var samp kbd sub sup i b u mark bdi span; #text @phrasing
        q; #text @phrasing; cite
        bdo; #text @phrasing; dir!=direction
        ruby; #text @phrasing rb rt rp rtc
        rb rt rtc rp; #text @phrasing rt rp
        data; #text @phrasing; value!
        time; #text @phrasing; datetime=time
        ins del; #text #as-parent; cite datetime=time
        picture; source img! @scripts
        source; ; src type media srcset sizes width=natural height=natural
        img; ; src!=text alt srcset sizes crossorigin=crossorigin usemap=hash-name ismap=boolean width=natural height=natural decoding=decoding loading=loading referrerpolicy fetchpriority border=zero longdesc name
        iframe; #text; src srcdoc name sandbox allow allowfullscreen=boolean width=natural height=natural referrerpolicy loading=loading
        embed; ; src type width=natural height=natural
        object; #text #as-parent; data type name form usemap=hash-name width=natural height=natural
        video; #text #as-parent source track; src crossorigin=crossorigin poster preload=preload autoplay=boolean playsinline=boolean loop=boolean muted=boolean controls=boolean width=natural height=natural
        audio; #text #as-parent source track; src crossorigin=crossorigin preload=preload autoplay=boolean loop=boolean muted=boolean controls=boolean
        track; ; src! kind=track-kind srclang label=text default=boolean
        map; #text #as-parent; name!
        area; ; alt coords shape=shape href target download ping rel referrerpolicy hreflang type
        table; caption? colgroup thead? tbody tfoot? tr @scripts; border=table-border
        caption; #text @flow
        colgroup; col @scripts; span=natural
        col; ; span=natural
        tbody thead tfoot; tr @scripts
        tr; td th @scripts
        td; #text @flow; colspan=natural rowspan=natural headers
        th; #text @flow; colspan=natural rowspan=natural headers scope=scope abbr
        form; #text @flow; accept-charset action=text autocomplete enctype=form-type method=form-method name=text novalidate=boolean target rel
        label; #text @phrasing; for
        input; ; accept alt autocomplete checked=boolean dirname disabled=boolean form formaction formenctype=form-type formmethod=form-method formnovalidate=boolean formtarget height=natural list max maxlength=natural min minlength=natural multiple=boolean name pattern placeholder popovertarget popovertargetaction readonly=boolean required=boolean size=natural src step type=input-type value width=natural capture
        button; #text @phrasing; command commandfor disabled=boolean form formaction formenctype=form-type formmethod=form-method formnovalidate=boolean formtarget name popovertarget popovertargetaction type=button-type value
        select; option optgroup hr button @scripts; autocomplete disabled=boolean form multiple=boolean name required=boolean size=natural
        datalist; #text @phrasing option
        optgroup; option @scripts; disabled=boolean label!
        option; #text; disabled=boolean label selected=boolean value
        textarea; #text; autocomplete cols=natural dirname disabled=boolean form maxlength=natural minlength=natural name placeholder readonly=boolean required=boolean rows=natural wrap
        output; #text @phrasing; for form name
        progress; #text @phrasing; value=number max=number
        meter; #text @phrasing; value!=number min=number max=number low=number high=number optimum=number
        fieldset; #text legend? @flow; disabled=boolean form name
        legend; #text @phrasing @heading
        details; #text summary! @flow; open=boolean name
        summary; #text @phrasing @heading
        dialog; #text @flow; open=boolean
        script; #text; src type charset=utf8 async=boolean defer=boolean crossorigin=crossorigin integrity referrerpolicy nomodule=boolean blocking fetchpriority language
        noscript; #text #as-parent link meta style
        template; #any
        slot; #text #as-parent; name
        canvas; #text #as-parent; width=natural height=natural
        epub:switch; #order #through epub:case+ epub:default!; id=id
        epub:case; #text #as-parent #foreign; required-namespace! id=id
        epub:default; #text #as-parent; id=id
        epub:trigger; ; ref! action! ev:event ev:observer id=id
        """,
        """
        accesskey aria-* autocapitalize autocorrect autofocus=boolean class contenteditable data-* dir=direction draggable=true-false
        enterkeyhint exportparts hidden=hidden id=id inert=boolean inputmode is itemid itemprop itemref itemscope=boolean itemtype lang
        nonce on* part popover slot spellcheck style tabindex=integer title translate=yes-no writingsuggestions role its-allowed-characters its-annotators-ref its-line-break-type its-loc-note its-loc-note-ref its-loc-note-type
        its-loc-quality-issue-comment its-loc-quality-issue-enabled=yes-no its-loc-quality-issue-profile-ref its-loc-quality-issue-severity
        its-loc-quality-issue-type its-loc-quality-issues-ref its-loc-quality-rating-profile-ref its-loc-quality-rating-score
        its-loc-quality-rating-score-threshold its-loc-quality-rating-vote its-loc-quality-rating-vote-threshold its-locale-filter-list
        its-locale-filter-type its-mt-confidence its-org its-org-ref its-person its-person-ref its-provenance-records-ref its-rev-org
        its-rev-org-ref its-rev-person its-rev-person-ref its-rev-tool its-rev-tool-ref its-storage-encoding its-storage-size
        its-ta-class-ref its-ta-confidence its-ta-ident its-ta-ident-ref its-ta-source its-term=yes-no its-term-confidence
        its-term-info-ref its-tool its-tool-ref its-within-text xml:lang xml:base
        xml:space epub:type ssml:ph ssml:alphabet about content datatype inlist prefix property rel resource rev typeof vocab
        """,
        IsValue
    )
    {
        AllowsForeignAttributes = true,
        HasCustomElements = true,
        ForeignElements = [Svg, MathMl],
    };

    internal static readonly Grammar Epub2 = new(
        s_prefixes,
        """
        @inline; a abbr acronym applet b basefont bdo big br button cite code del dfn em font i iframe img input ins kbd label map object q ruby s samp script select small span strike strong sub sup svg:svg textarea tt u var epub:switch
        @block; address blockquote center del dir div dl fieldset form h1 h2 h3 h4 h5 h6 hr ins isindex menu noframes noscript ol p pre script svg:svg table ul epub:switch
        @flow; @inline @block
        html; #order head! body!; version profile
        head; base? link meta object script style title!; profile
        title; #text
        base; ; href! target
        link; ; href rel media type hreflang rev target charset
        meta; ; name content! http-equiv scheme
        style; #text; media type! title xml:space
        script; #text; src type! charset defer xml:space language
        noscript; @block
        body; @block; bgcolor text link vlink alink background
        div; #text @flow; align
        h1 h2 h3 h4 h5 h6 p; #text @inline; align
        pre; #text @inline; width xml:space
        address; #text @inline p
        blockquote; @block; cite
        center; #text @flow
        hr; ; align noshade size width
        br; ; clear
        ul ol dir menu; li+; compact type start
        li; #text @flow; type value
        dl; dt dd; compact
        dt; #text @inline
        dd; #text @flow
        a; #text @inline; href name rel rev charset type hreflang shape coords target
        abbr acronym b big cite code dfn em i kbd s samp small span strike strong sub sup tt u var; #text @inline
        bdo; #text @inline; dir!
        q; #text @inline; cite
        font basefont; #text @inline; size color face
        ins del; #text @flow; cite datetime
        ruby; rb rt rp rbc rtc
        rb rt rp; #text @inline; rbspan
        rbc rtc; rb rt
        img; ; src! alt! longdesc height width usemap ismap name align border hspace vspace
        object; #text param @flow; declare classid codebase data type codetype archive standby height width usemap name align border hspace vspace
        param; ; name value valuetype type
        applet; #text param @flow; codebase archive code object alt name width height align hspace vspace
        iframe; #text @flow; src name longdesc frameborder marginwidth marginheight scrolling align height width
        map; @block area; name
        area; ; shape coords href nohref alt! target
        table; #order caption? col colgroup thead? tfoot? tbody tr; summary width border frame rules cellspacing cellpadding align bgcolor
        caption; #text @inline; align
        colgroup; col; span width align char charoff valign
        col; ; span width align char charoff valign
        thead tfoot tbody; tr+; align char charoff valign
        tr; td th; align char charoff valign bgcolor
        td th; #text @flow; abbr axis headers scope rowspan colspan align char charoff valign nowrap bgcolor width height
        form; #text @flow; action! method enctype accept accept-charset name target
        label; #text @inline; for
        input; ; type name value checked disabled readonly size maxlength src alt usemap ismap accept align
        select; option optgroup; name size multiple disabled
        optgroup; option; disabled label!
        option; #text; selected disabled label value
        textarea; #text; name rows! cols! disabled readonly
        fieldset; #text legend @flow
        legend; #text @inline; align
        button; #text @flow; name value type disabled
        epub:switch; #order #through epub:case+ epub:default!; id
        epub:case; #text #foreign @flow; required-namespace id
        epub:default; #text @flow; id
        """,
        "class id=id title style dir lang xml:lang xml:base accesskey tabindex on*",
        IsValue
    )
    {
        ForeignElements = [Svg],
    };

    internal static bool IsValue(string kind, string value) =>
        kind switch
        {
            "id" => value.Trim().Length > 0 && !value.Trim().Any(char.IsWhiteSpace),
            "text" => value.Trim().Length > 0,
            "boolean" => true,
            "utf8" => value.Equals("utf-8", StringComparison.OrdinalIgnoreCase),
            "zero" => value == "0",
            "table-border" => value is "" or "1",
            "hash-name" => value.Length > 1 && value[0] == '#',
            "integer" => IntegerPattern().IsMatch(value),
            "natural" => NaturalPattern().IsMatch(value),
            "number" => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _),
            "direction" => Is(value, "ltr rtl auto"),
            "true-false" => Is(value, "true false"),
            "yes-no" => value.Length == 0 || Is(value, "yes no"),
            "hidden" => value.Length == 0 || Is(value, "hidden until-found"),
            "crossorigin" => value.Length == 0 || Is(value, "anonymous use-credentials"),
            "decoding" => Is(value, "sync async auto"),
            "loading" => Is(value, "lazy eager"),
            "preload" => value.Length == 0 || Is(value, "none metadata auto"),
            "track-kind" => Is(value, "subtitles captions descriptions chapters metadata"),
            "shape" => Is(value, "circle default poly rect"),
            "scope" => Is(value, "row col rowgroup colgroup"),
            "list-type" => value is "1" or "a" or "A" or "i" or "I",
            "form-method" => Is(value, "get post dialog"),
            "form-type" => Is(value, "application/x-www-form-urlencoded multipart/form-data text/plain"),
            "button-type" => Is(value, "submit reset button"),
            "input-type" => Is(
                value,
                "hidden text search tel url email password date month week time datetime-local number range color checkbox radio file submit image reset button"
            ),
            "time" => IsTime(value),
            _ => true,
        };

    private static bool Is(string value, string words) => words.Split(' ').Contains(value, StringComparer.OrdinalIgnoreCase);

    /// <summary>Whether a text is a date, a time, an offset, a week or a duration as HTML writes them.</summary>
    internal static bool IsTime(string text)
    {
        string value = text.Trim();
        if (DurationPattern().IsMatch(value) || WordDurationPattern().IsMatch(value) || OffsetPattern().IsMatch(value))
            return true;
        if (WeekPattern().Match(value) is { Success: true } week)
            return Number(week, 1) > 0 && Number(week, 2) is >= 1 and <= 53;
        Match match = DatePattern().Match(value);
        if (!match.Success)
            return false;
        int year = match.Groups["y"].Success ? Number(match, "y") : 4,
            month = match.Groups["m"].Success ? Number(match, "m") : 1,
            day = match.Groups["d"].Success ? Number(match, "d") : 1;
        return year > 0
            && month is >= 1 and <= 12
            && day >= 1
            && day <= DateTime.DaysInMonth(Math.Clamp(year, 1, 9999), month)
            && (!match.Groups["h"].Success || (Number(match, "h") < 24 && Number(match, "i") < 60))
            && (!match.Groups["s"].Success || Number(match, "s") < 60);
    }

    private static int Number(Match match, int group) => Number(match.Groups[group].Value);

    private static int Number(Match match, string group) => Number(match.Groups[group].Value);

    private static int Number(string digits) =>
        int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : int.MaxValue;

    [GeneratedRegex(@"^\s*[+-]?[0-9]+\s*$")]
    private static partial Regex IntegerPattern();

    [GeneratedRegex(@"^\s*\+?[0-9]+\s*$")]
    private static partial Regex NaturalPattern();

    [GeneratedRegex(
        @"^(?:(?:(?<y>[0-9]{4,})(?:-(?<m>[0-9]{2})(?:-(?<d>[0-9]{2}))?)?|(?:--)?(?<m>[0-9]{2})-(?<d>[0-9]{2})|(?<h>[0-9]{2}):(?<i>[0-9]{2})(?::(?<s>[0-9]{2})(?:\.[0-9]{1,3})?)?)|(?<y>[0-9]{4,})-(?<m>[0-9]{2})-(?<d>[0-9]{2})[T ](?<h>[0-9]{2}):(?<i>[0-9]{2})(?::(?<s>[0-9]{2})(?:\.[0-9]{1,3})?)?(?:Z|[+-][0-9]{2}:?[0-9]{2})?)$"
    )]
    private static partial Regex DatePattern();

    [GeneratedRegex(@"^([0-9]{4,})-W([0-9]{2})$")]
    private static partial Regex WeekPattern();

    [GeneratedRegex(@"^(?:Z|[+-][0-9]{2}:?[0-9]{2})$")]
    private static partial Regex OffsetPattern();

    [GeneratedRegex(
        @"^P(?:[0-9]+D|(?:[0-9]+D)?T(?:[0-9]+H(?:[0-9]+M)?(?:[0-9]+(?:\.[0-9]{1,3})?S)?|[0-9]+M(?:[0-9]+(?:\.[0-9]{1,3})?S)?|[0-9]+(?:\.[0-9]{1,3})?S))$"
    )]
    private static partial Regex DurationPattern();

    [GeneratedRegex(@"^(?:[0-9]+\s*[wdhmWDHM]\s*|[0-9]+(?:\.[0-9]{1,3})?\s*[sS]\s*)+$")]
    private static partial Regex WordDurationPattern();
}
