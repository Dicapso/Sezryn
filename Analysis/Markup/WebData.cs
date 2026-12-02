namespace Sezryn.Analysis.Markup;

/// <summary>HTML Living Standard və CSS spesifikasiyalarındakı standart adlar.</summary>
static class WebData
{
    static HashSet<string> Set(string words) => words.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);

    public static readonly HashSet<string> Tags = Set(
        "a abbr address area article aside audio b base bdi bdo blockquote body br button canvas caption cite code col colgroup data datalist " +
        "dd del details dfn dialog div dl dt em embed fieldset figcaption figure footer form h1 h2 h3 h4 h5 h6 head header hgroup hr html i iframe " +
        "img input ins kbd label legend li link main map mark menu meta meter nav noscript object ol optgroup option output p picture pre " +
        "progress q rp rt ruby s samp script search section select slot small source span strong style sub summary sup table tbody td template " +
        "textarea tfoot th thead time title tr track u ul var video wbr " +
        // SVG və MathML HTML daxilində
        "svg path g circle rect line polyline polygon ellipse text tspan defs use symbol lineargradient radialgradient stop clippath mask " +
        "pattern image foreignobject marker filter math");

    public static readonly HashSet<string> Void = Set("area base br col embed hr img input link meta source track wbr");

    /// <summary>Bağlanmasa da qanuni olanlar: brauzer özü bağlayır.</summary>
    public static readonly HashSet<string> OptionalEnd = Set("p li dt dd tr td th thead tbody tfoot option optgroup rt rp colgroup caption html head body");

    public static readonly HashSet<string> GlobalAttributes = Set(
        "accesskey autocapitalize autofocus class contenteditable dir draggable enterkeyhint hidden id inert inputmode is itemid itemprop " +
        "itemref itemscope itemtype lang nonce part popover slot spellcheck style tabindex title translate role xmlns");

    public static readonly Dictionary<string, HashSet<string>> TagAttributes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["a"] = Set("href target download rel hreflang type referrerpolicy ping"),
        ["area"] = Set("alt coords shape href target download rel referrerpolicy"),
        ["audio"] = Set("src controls autoplay loop muted preload crossorigin"),
        ["video"] = Set("src controls autoplay loop muted preload poster width height playsinline crossorigin"),
        ["base"] = Set("href target"),
        ["blockquote"] = Set("cite"),
        ["button"] = Set("type name value disabled form formaction formmethod formenctype formnovalidate formtarget popovertarget popovertargetaction"),
        ["canvas"] = Set("width height"),
        ["col"] = Set("span"), ["colgroup"] = Set("span"),
        ["data"] = Set("value"),
        ["del"] = Set("cite datetime"), ["ins"] = Set("cite datetime"),
        ["details"] = Set("open name"), ["dialog"] = Set("open"),
        ["embed"] = Set("src type width height"),
        ["fieldset"] = Set("disabled form name"),
        ["form"] = Set("action method enctype target novalidate autocomplete name accept-charset rel"),
        ["iframe"] = Set("src srcdoc name sandbox allow allowfullscreen width height loading referrerpolicy frameborder"),
        ["img"] = Set("src srcset sizes alt width height loading decoding usemap ismap crossorigin referrerpolicy fetchpriority"),
        ["input"] = Set("type name value placeholder required disabled readonly checked min max step minlength maxlength pattern size " +
                        "multiple accept autocomplete list form formaction formmethod src alt width height dirname capture"),
        ["label"] = Set("for form"),
        ["li"] = Set("value"),
        ["link"] = Set("rel href type media sizes crossorigin integrity hreflang as referrerpolicy disabled fetchpriority"),
        ["map"] = Set("name"),
        ["meta"] = Set("name content charset http-equiv media property"),
        ["meter"] = Set("value min max low high optimum"),
        ["object"] = Set("data type name form width height"),
        ["ol"] = Set("reversed start type"),
        ["optgroup"] = Set("label disabled"),
        ["option"] = Set("value selected disabled label"),
        ["output"] = Set("for form name"),
        ["progress"] = Set("value max"),
        ["q"] = Set("cite"),
        ["script"] = Set("src type async defer crossorigin integrity nomodule referrerpolicy charset blocking"),
        ["select"] = Set("name multiple required disabled size form autocomplete"),
        ["slot"] = Set("name"),
        ["source"] = Set("src srcset sizes type media width height"),
        ["style"] = Set("media blocking"),
        ["td"] = Set("colspan rowspan headers"), ["th"] = Set("colspan rowspan headers scope abbr"),
        ["template"] = Set("shadowrootmode"),
        ["textarea"] = Set("name rows cols placeholder required disabled readonly maxlength minlength wrap autocomplete form dirname"),
        ["time"] = Set("datetime"),
        ["track"] = Set("kind src srclang label default"),
        ["html"] = Set("lang manifest"),
    };

    public static readonly HashSet<string> Events = Set(
        "onclick ondblclick onmousedown onmouseup onmouseover onmouseout onmousemove onmouseenter onmouseleave onkeydown onkeyup onkeypress " +
        "onchange oninput onsubmit onreset onfocus onblur onload onunload onerror onresize onscroll onselect oncontextmenu ondrag ondrop " +
        "ondragstart ondragend ondragover ondragenter ondragleave onwheel ontouchstart ontouchend ontouchmove onplay onpause onended " +
        "oninvalid onbeforeunload onpointerdown onpointerup onpointermove onanimationend ontransitionend");

    public static bool KnownAttribute(string tag, string name)
    {
        name = name.ToLowerInvariant();
        if (name.StartsWith("data-") || name.StartsWith("aria-") || name.Contains(':') || name.StartsWith('@') || name.StartsWith("v-") || name.StartsWith("x-") || name.StartsWith("hx-"))
            return true;
        if (GlobalAttributes.Contains(name) || Events.Contains(name)) return true;
        // SVG atributları çoxdur, yoxlamırıq
        if (!Tags.Contains(tag) || tag.Contains('-') || "svg path g circle rect line polyline polygon ellipse text tspan defs use symbol lineargradient radialgradient stop clippath mask pattern image foreignobject marker filter math".Split(' ').Contains(tag.ToLowerInvariant()))
            return true;
        return TagAttributes.TryGetValue(tag, out var own) && own.Contains(name);
    }

    public static IEnumerable<string> AttributesFor(string tag) =>
        (TagAttributes.TryGetValue(tag, out var own) ? own : Enumerable.Empty<string>()).Concat(GlobalAttributes).Concat(Events);

    public static readonly HashSet<string> CssProperties = Set(
        "accent-color align-content align-items align-self all animation animation-delay animation-direction animation-duration " +
        "animation-fill-mode animation-iteration-count animation-name animation-play-state animation-timing-function appearance aspect-ratio " +
        "backdrop-filter backface-visibility background background-attachment background-blend-mode background-clip background-color " +
        "background-image background-origin background-position background-position-x background-position-y background-repeat background-size " +
        "block-size border border-block border-block-end border-block-start border-bottom border-bottom-color border-bottom-left-radius " +
        "border-bottom-right-radius border-bottom-style border-bottom-width border-collapse border-color border-end-end-radius " +
        "border-end-start-radius border-image border-image-outset border-image-repeat border-image-slice border-image-source border-image-width " +
        "border-inline border-inline-end border-inline-start border-left border-left-color border-left-style border-left-width border-radius " +
        "border-right border-right-color border-right-style border-right-width border-spacing border-start-end-radius border-start-start-radius " +
        "border-style border-top border-top-color border-top-left-radius border-top-right-radius border-top-style border-top-width border-width " +
        "bottom box-decoration-break box-shadow box-sizing break-after break-before break-inside caption-side caret-color clear clip clip-path " +
        "color color-scheme column-count column-fill column-gap column-rule column-rule-color column-rule-style column-rule-width column-span " +
        "column-width columns contain container container-name container-type content content-visibility counter-increment counter-reset " +
        "counter-set cursor direction display empty-cells fill filter flex flex-basis flex-direction flex-flow flex-grow flex-shrink flex-wrap " +
        "float font font-display font-family font-feature-settings font-kerning font-optical-sizing font-size font-size-adjust font-stretch " +
        "font-style font-synthesis font-variant font-variant-caps font-variant-ligatures font-variant-numeric font-variation-settings " +
        "font-weight gap grid grid-area grid-auto-columns grid-auto-flow grid-auto-rows grid-column grid-column-end grid-column-gap " +
        "grid-column-start grid-gap grid-row grid-row-end grid-row-gap grid-row-start grid-template grid-template-areas grid-template-columns " +
        "grid-template-rows height hyphens image-rendering inline-size inset inset-block inset-block-end inset-block-start inset-inline " +
        "inset-inline-end inset-inline-start isolation justify-content justify-items justify-self left letter-spacing line-break line-clamp " +
        "line-height list-style list-style-image list-style-position list-style-type margin margin-block margin-block-end margin-block-start " +
        "margin-bottom margin-inline margin-inline-end margin-inline-start margin-left margin-right margin-top marker mask mask-image " +
        "max-block-size max-height max-inline-size max-width min-block-size min-height min-inline-size min-width mix-blend-mode object-fit " +
        "object-position offset opacity order orphans outline outline-color outline-offset outline-style outline-width overflow overflow-anchor " +
        "overflow-wrap overflow-x overflow-y overscroll-behavior overscroll-behavior-x overscroll-behavior-y padding padding-block " +
        "padding-block-end padding-block-start padding-bottom padding-inline padding-inline-end padding-inline-start padding-left padding-right " +
        "padding-top page-break-after page-break-before page-break-inside paint-order perspective perspective-origin place-content place-items " +
        "place-self pointer-events position print-color-adjust quotes resize right rotate row-gap scale scroll-behavior scroll-margin " +
        "scroll-margin-top scroll-padding scroll-padding-top scroll-snap-align scroll-snap-stop scroll-snap-type scrollbar-color " +
        "scrollbar-gutter scrollbar-width shape-outside src stroke stroke-dasharray stroke-dashoffset stroke-linecap stroke-linejoin stroke-width " +
        "tab-size table-layout text-align text-align-last text-decoration text-decoration-color text-decoration-line text-decoration-style " +
        "text-decoration-thickness text-emphasis text-indent text-justify text-orientation text-overflow text-rendering text-shadow " +
        "text-transform text-underline-offset text-underline-position text-wrap top touch-action transform transform-box transform-origin " +
        "transform-style transition transition-behavior transition-delay transition-duration transition-property transition-timing-function " +
        "translate unicode-bidi user-select vertical-align view-transition-name visibility white-space white-space-collapse widows width " +
        "will-change word-break word-spacing word-wrap writing-mode z-index zoom unicode-range font-named-instance size " +
        "forced-color-adjust text-size-adjust mask-clip mask-composite mask-mode mask-origin mask-position mask-repeat mask-size mask-type " +
        "math-style math-depth hanging-punctuation initial-letter overflow-clip-margin overflow-block overflow-inline scroll-snap-margin " +
        "scroll-margin-bottom scroll-margin-left scroll-margin-right scroll-padding-bottom scroll-padding-left scroll-padding-right " +
        "text-emphasis-color text-emphasis-position text-emphasis-style anchor-name position-anchor field-sizing interpolate-size " +
        "font-palette font-variant-east-asian font-variant-position font-variant-alternates font-synthesis-weight font-synthesis-style " +
        "stop-color stop-opacity fill-opacity fill-rule stroke-opacity stroke-miterlimit shape-rendering vector-effect");

    public static readonly HashSet<string> AtRules = Set("@media @import @font-face @keyframes @supports @page @charset @namespace @layer @container @property @counter-style @font-feature-values @scope @starting-style @-webkit-keyframes");

    public static readonly HashSet<string> Units = Set("px em rem % vh vw vmin vmax vb vi svh lvh dvh svw lvw dvw ch ex cm mm in pt pc q s ms deg rad grad turn fr dpi dpcm dppx x cqw cqh cqi cqb lh rlh hz khz");

    public static readonly Dictionary<string, string[]> CssValues = new(StringComparer.OrdinalIgnoreCase)
    {
        ["display"] = "block inline inline-block flex inline-flex grid inline-grid none contents table table-row table-cell list-item flow-root".Split(' '),
        ["position"] = "static relative absolute fixed sticky".Split(' '),
        ["overflow"] = "visible hidden scroll auto clip".Split(' '),
        ["text-align"] = "left right center justify start end".Split(' '),
        ["flex-direction"] = "row row-reverse column column-reverse".Split(' '),
        ["justify-content"] = "flex-start flex-end center space-between space-around space-evenly start end stretch".Split(' '),
        ["align-items"] = "flex-start flex-end center baseline stretch start end".Split(' '),
        ["cursor"] = "pointer default text move not-allowed wait help crosshair grab grabbing auto none".Split(' '),
        ["font-weight"] = "normal bold bolder lighter 100 200 300 400 500 600 700 800 900".Split(' '),
        ["visibility"] = "visible hidden collapse".Split(' '),
        ["box-sizing"] = "border-box content-box".Split(' '),
        ["white-space"] = "normal nowrap pre pre-wrap pre-line break-spaces".Split(' '),
        ["float"] = "left right none inline-start inline-end".Split(' '),
        ["text-transform"] = "none uppercase lowercase capitalize".Split(' '),
        ["object-fit"] = "fill contain cover none scale-down".Split(' '),
    };

    public static readonly string[] CommonValues = "inherit initial unset revert auto none transparent currentColor".Split(' ');
}
