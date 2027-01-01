using System.Runtime.CompilerServices;
using Darkraise.Css;
using Darkraise.Css.Cascade;
using Darkraise.Css.Syntax;
using Darkraise.Css.Values;
using Darkraise.Scripting;
using Darkraise.Scripting.Runtime;
using Darkraise.Text.Html.Core;

namespace Darkraise.Web.Bindings;

// The object model of style sheets (CSSOM §6): the sheets of elements and those that scripts make, their rules, and the
// sheets given to a document or a shadow tree. The cascade reads the same rules, and a rule put behind the others is the only
// one it reads then.
internal sealed partial class DomBindings
{
    private readonly Dictionary<CssRuleKind, JsObject> _rulePrototypes = [];
    private readonly ConditionalWeakTable<ScriptedSheet, DomStyleSheet> _sheets = [];
    private JsObject _sheetPrototype = null!;
    private JsObject _ruleListPrototype = null!;
    private JsObject _sheetListPrototype = null!;
    private JsObject _sheetMediaPrototype = null!;
    private DomSheetList? _documentSheets;

    // The trees whose adopted sheets a script was given in this task: what it does to the array counts.
    private readonly List<HtmlNode> _adopting = [];

    internal JsObject RulePrototype(CssRuleKind kind) => _rulePrototypes[kind];

    // The sheet of a style or link element, null while it has none.
    internal JsValue SheetOf(HtmlElement element) =>
        Page.Styles.ScriptedSheetOf(element) is { } sheet ? Wrap(sheet).AsValue() : JsValue.Null;

    private DomStyleSheet Wrap(ScriptedSheet sheet)
    {
        if (_sheets.TryGetValue(sheet, out DomStyleSheet? known))
            return known;
        Heap.Allocate(4 * Heap.ObjectBytes);
        var made = new DomStyleSheet(_sheetPrototype, this, sheet, isConstructed: false);
        _sheets.Add(sheet, made);
        return made;
    }

    private void AddSheets()
    {
        JsObject p = new(Realm.ObjectPrototype);
        NativeFunction styleSheet = Interface("StyleSheet", p, null, null);
        Getter(p, "type", static (_, _, _) => "text/css");
        Getter(p, "href", static (_, self, _) => SheetThis(self).Sheet.Source is { } source ? source : JsValue.Null);
        Getter(p, "ownerNode", static (realm, self, _) => Of(realm).Wrap(OwnerOf(SheetThis(self))));
        Getter(
            p,
            "parentStyleSheet",
            static (_, self, _) =>
            {
                SheetThis(self);
                return JsValue.Null;
            }
        );
        Getter(
            p,
            "title",
            static (_, self, _) =>
                OwnerOf(SheetThis(self))?.GetAttributeValue("title") is { Length: > 0 } title ? title : JsValue.Null
        );
        Getter(
            p,
            "media",
            static (realm, self, _) =>
            {
                DomStyleSheet sheet = SheetThis(self);
                return (
                    sheet.Media ??= new DomMedia(
                        Of(realm)._sheetMediaPrototype,
                        sheet,
                        () => sheet.Sheet.MediaText ?? OwnerOf(sheet)?.GetAttributeValue("media") ?? "",
                        text =>
                        {
                            sheet.Sheet.MediaText = text;
                            sheet.Dom.Page.Styles.SheetChanged(sheet.Sheet);
                        }
                    )
                ).AsValue();
            },
            static (realm, self, arguments) =>
            {
                ((DomMedia)self.AsObject.Get("media").AsObject).Text = TextOrEmpty(realm, Argument(arguments, 0));
                return JsValue.Undefined;
            }
        );
        Getter(
            p,
            "disabled",
            static (_, self, _) => SheetThis(self).Sheet.IsDisabled,
            static (realm, self, arguments) =>
            {
                ScriptedSheet sheet = SheetThis(self).Sheet;
                bool isDisabled = Operations.ToBoolean(Argument(arguments, 0));
                if (sheet.IsDisabled == isDisabled)
                    return JsValue.Undefined;
                if (sheet.Owner is { LocalName: "style" } style)
                {
                    Of(realm).Page.Styles.SetDisabled(style, isDisabled);
                    return JsValue.Undefined;
                }
                sheet.IsDisabled = isDisabled;
                Of(realm).Page.Styles.SheetChanged(sheet);
                return JsValue.Undefined;
            }
        );
        AddStyleSheet(styleSheet);
        _ruleListPrototype = Indexed("CSSRuleList");
        _sheetListPrototype = Indexed("StyleSheetList");
        AddMedia();
        AddRules();
        Getter(
            DocumentPrototype,
            "styleSheets",
            static (realm, self, _) =>
            {
                HtmlDocument document = DocumentThis(self);
                DomBindings dom = Of(realm);
                return document.Inert is null
                    ? (dom._documentSheets ??= new DomSheetList(dom._sheetListPrototype, dom, document)).AsValue()
                    : new DomSheetList(dom._sheetListPrototype, dom, document).AsValue();
            }
        );
        Getter(
            _shadowRootPrototype,
            "styleSheets",
            static (realm, self, _) =>
            {
                HtmlShadowRoot root = ShadowThis(self);
                DomNode wrapper = This(self);
                return (wrapper.Sheets ??= new DomSheetList(Of(realm)._sheetListPrototype, Of(realm), root)).AsValue();
            }
        );
        foreach (
            (JsObject target, string type) in new[] { (DocumentPrototype, "Document"), (_shadowRootPrototype, "ShadowRoot") }
        )
            Getter(
                target,
                "adoptedStyleSheets",
                static (realm, self, _) => Of(realm).AdoptedSheets(TreeThis(self)).AsValue(),
                (realm, self, arguments) =>
                {
                    HtmlNode tree = TreeThis(self);
                    DomBindings dom = Of(realm);
                    dom.Adopt(tree, dom.SheetsIn(Argument(arguments, 0), type));
                    return JsValue.Undefined;
                }
            );
        foreach (string owner in new[] { "style", "link" })
            Getter(_elementPrototypes[owner], "sheet", static (realm, self, _) => Of(realm).SheetOf(ElementThis(self)));
    }

    private static HtmlNode TreeThis(JsValue self) =>
        (self.ObjectOrNull as DomNode)?.Node is { } node and (HtmlDocument or HtmlShadowRoot)
            ? node
            : throw JsException.Type("Illegal invocation");

    private static DomStyleSheet SheetThis(JsValue self) =>
        self.ObjectOrNull as DomStyleSheet ?? throw JsException.Type("Illegal invocation");

    // The element that still has the sheet.
    private static HtmlElement? OwnerOf(DomStyleSheet sheet) =>
        sheet.Sheet.Owner is { } owner && ReferenceEquals(sheet.Dom.Page.Styles.KnownSheetOf(owner), sheet.Sheet) ? owner : null;

    private JsObject Indexed(string name)
    {
        var p = new JsObject(Realm.ObjectPrototype);
        Interface(name, p, null, null);
        Getter(p, "length", static (_, self, _) => IndexedThis(self).Count);
        Method(
            p,
            "item",
            1,
            (realm, self, arguments) =>
            {
                RequireArguments(arguments, 1, "item", name);
                DomIndexed list = IndexedThis(self);
                double index = Operations.ToIntegerOrInfinity(Operations.ToNumber(realm, arguments[0]));
                return index >= 0 && index < list.Count ? list.ItemAt((int)index) : JsValue.Null;
            }
        );
        p.Add(Realm.SymbolIterator, Realm.ArrayValues, PropertyFlags.Hidden);
        return p;
    }

    private static DomIndexed IndexedThis(JsValue self) =>
        self.ObjectOrNull as DomIndexed ?? throw JsException.Type("Illegal invocation");

    private void AddStyleSheet(NativeFunction parent)
    {
        JsObject p = _sheetPrototype = new JsObject(parent.Get("prototype").AsObject);
        Interface(
            "CSSStyleSheet",
            p,
            parent,
            static (realm, arguments, newTarget) => Of(realm).NewSheet(Argument(arguments, 0), newTarget)
        );
        Getter(p, "ownerRule", static (_, _, _) => JsValue.Null);
        foreach (string name in new[] { "cssRules", "rules" })
            Getter(
                p,
                name,
                (realm, self, _) =>
                {
                    DomStyleSheet sheet = SheetThis(self);
                    RequireReadable(sheet, $"Failed to read the '{name}' property from 'CSSStyleSheet'");
                    return (sheet.List ??= new DomRuleList(Of(realm)._ruleListPrototype, sheet, null)).AsValue();
                }
            );
        Method(
            p,
            "insertRule",
            1,
            static (realm, self, arguments) =>
            {
                RequireArguments(arguments, 1, "insertRule", "CSSStyleSheet");
                string text = Text(realm, arguments[0]);
                return Of(realm).InsertRule(SheetThis(self), text, Index(realm, Argument(arguments, 1)), "insertRule");
            }
        );
        Method(
            p,
            "addRule",
            0,
            static (realm, self, arguments) =>
            {
                DomStyleSheet sheet = SheetThis(self);
                string selector = Argument(arguments, 0) is { IsUndefined: false } given ? Text(realm, given) : "undefined";
                string style = Argument(arguments, 1) is { IsUndefined: false } declared ? Text(realm, declared) : "undefined";
                uint at = Argument(arguments, 2).IsUndefined ? (uint)sheet.Sheet.Rules.Count : Index(realm, arguments[2]);
                Of(realm).InsertRule(sheet, $"{selector} {{ {style} }}", at, "addRule");
                return -1;
            }
        );
        foreach (string name in new[] { "deleteRule", "removeRule" })
            Method(
                p,
                name,
                name == "deleteRule" ? 1 : 0,
                (realm, self, arguments) =>
                {
                    DomStyleSheet sheet = SheetThis(self);
                    if (name == "deleteRule")
                        RequireArguments(arguments, 1, name, "CSSStyleSheet");
                    RequireReadable(sheet, $"Failed to execute '{name}' on 'CSSStyleSheet'");
                    uint index = Index(realm, Argument(arguments, 0));
                    List<CssRule> rules = sheet.Sheet.Rules;
                    if (index >= rules.Count)
                        throw Of(realm).BadIndex(name, "CSSStyleSheet", index, rules.Count - 1);
                    Heap.Step(1 + (rules.Count - (int)index) / 16);
                    sheet.Forget(rules[(int)index]);
                    sheet.Sheet.RemoveAt((int)index);
                    Of(realm).Page.Styles.SheetChanged(sheet.Sheet);
                    return JsValue.Undefined;
                }
            );
        Method(
            p,
            "replaceSync",
            1,
            static (realm, self, arguments) =>
            {
                RequireArguments(arguments, 1, "replaceSync", "CSSStyleSheet");
                Of(realm).ReplaceRules(SheetThis(self), Text(realm, arguments[0]), "replaceSync");
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "replace",
            1,
            static (realm, self, arguments) =>
            {
                RequireArguments(arguments, 1, "replace", "CSSStyleSheet");
                var promise = new JsPromise(realm.PromisePrototype);
                try
                {
                    Of(realm).ReplaceRules(SheetThis(self), Text(realm, arguments[0]), "replace");
                    realm.ResolvePromise(promise, self);
                }
                catch (JsException e)
                {
                    realm.RejectPromise(promise, realm.Materialize(e));
                }
                return promise.AsValue();
            }
        );
    }

    private JsException BadIndex(string method, string type, uint index, int last) =>
        Error(
            "IndexSizeError",
            method,
            type,
            $"The index provided ({index}) is larger than the maximum index ({Math.Max(last, 0)})."
        );

    private static uint Index(Realm realm, JsValue value) =>
        value.IsUndefined ? 0 : Operations.ToUint32(Operations.ToNumber(realm, value));

    private void RequireReadable(DomStyleSheet sheet, string action)
    {
        if (!sheet.Sheet.IsReadable)
            throw Realm.DomException("SecurityError", $"{action}: Cannot access rules");
    }

    private JsValue NewSheet(JsValue options, JsObject newTarget)
    {
        var sheet = new ScriptedSheet([]) { MediaText = "" };
        if (options is { ObjectOrNull: null, IsUndefined: false, IsNull: false })
            throw JsException.Type("Failed to construct 'CSSStyleSheet': The provided value is not of type 'CSSStyleSheetInit'.");
        if (options.ObjectOrNull is { } init)
        {
            JsValue media = init.Get("media");
            if (!media.IsUndefined)
                sheet.MediaText = Text(Realm, media.ObjectOrNull is DomMedia list ? list.Text : media);
            sheet.IsDisabled = Operations.ToBoolean(init.Get("disabled"));
        }
        Heap.Allocate(4 * Heap.ObjectBytes);
        var made = new DomStyleSheet(Realm.PrototypeFor(newTarget, _sheetPrototype), this, sheet, isConstructed: true);
        _sheets.Add(sheet, made);
        return made.AsValue();
    }

    private void ReplaceRules(DomStyleSheet sheet, string text, string method)
    {
        if (!sheet.IsConstructed)
            throw Error("NotAllowedError", method, "CSSStyleSheet", $"Can't call {method} on non-constructed CSSStyleSheets.");
        ChargeCss(text);
        StyleSheet parsed = StyleSheet.Parse(text);
        sheet.Clear();
        sheet.Sheet.Rules.AddRange(
            ScriptedRules.Kept(parsed.Rules, null).Where(static rule => rule is not CssAtRule { Name: "import" })
        );
        Heap.Step(1 + sheet.Sheet.Rules.Count);
        sheet.Sheet.Bytes = RuleTextFactor * text.Length;
        Heap.Allocate(sheet.Sheet.Bytes);
        Page.Styles.SheetChanged(sheet.Sheet);
    }

    // What the rules read from a text take, for each of its characters, about.
    internal const long RuleTextFactor = 24;

    // One rule from its text, or null; the declarations alone where they may stand by themselves.
    private static CssRule? ReadRule(string text, CssRule? parent)
    {
        ChargeCss(text);
        Heap.Allocate(RuleTextFactor * text.Length);
        IReadOnlyList<CssRule> read = StyleSheet.Parse(text).Rules;
        return read.Count == 1 && ScriptedRules.Kept(read, null, parent, AroundOf(parent)) is [var rule] ? rule : null;
    }

    private static CssSelector? AroundOf(CssRule? parent) => parent is CssStyleRule ? CssSelector.Parse("*") : null;

    private JsValue InsertRule(DomStyleSheet sheet, string text, uint index, string method)
    {
        RequireReadable(sheet, $"Failed to execute '{method}' on 'CSSStyleSheet'");
        List<CssRule> rules = sheet.Sheet.Rules;
        if (index > rules.Count)
            throw BadIndex(method, "CSSStyleSheet", index, rules.Count);
        if (ReadRule(text, null) is not { } rule)
            throw Error("SyntaxError", method, "CSSStyleSheet", $"Failed to parse the rule '{RuntimeIssues.Cut(text)}'.");
        if (sheet.IsConstructed && rule is CssAtRule { Name: "import" })
            throw Error("SyntaxError", method, "CSSStyleSheet", "Can't insert @import rules into a constructed stylesheet.");
        if (!MayStand(rules, (int)index, rule))
            throw Error("HierarchyRequestError", method, "CSSStyleSheet", "Failed to insert the rule.");
        Heap.Step(1 + (rules.Count - (int)index) / 16);
        sheet.Sheet.Insert((int)index, rule, RuleTextFactor * text.Length);
        if (index == rules.Count - 1)
            Page.Styles.RuleAppended(sheet.Sheet, rule);
        else
            Page.Styles.SheetChanged(sheet.Sheet);
        return index;
    }

    // Imports stand before the other rules, and namespaces after them alone.
    private static bool MayStand(List<CssRule> rules, int index, CssRule rule)
    {
        int stage = StageOf(rule);
        return (index == 0 || stage < 0 || StageOf(rules[index - 1]) <= stage)
            && (index == rules.Count || stage < 0 || StageOf(rules[index]) is var next && (next < 0 || stage <= next));

        static int StageOf(CssRule rule) =>
            rule switch
            {
                CssAtRule { Name: "layer", HasBlock: false } => -1,
                CssAtRule { Name: "import" } => 0,
                CssAtRule { Name: "namespace" } => 1,
                _ => 2,
            };
    }

    // MediaList.

    private void AddMedia()
    {
        JsObject p = _sheetMediaPrototype = Indexed("MediaList");
        Getter(
            p,
            "mediaText",
            static (_, self, _) => MediaOf(self).Text,
            static (realm, self, arguments) =>
            {
                MediaOf(self).Text = TextOrEmpty(realm, Argument(arguments, 0));
                return JsValue.Undefined;
            }
        );
        Method(p, "toString", 0, static (_, self, _) => MediaOf(self).Text);
        Method(
            p,
            "appendMedium",
            1,
            static (realm, self, arguments) =>
            {
                RequireArguments(arguments, 1, "appendMedium", "MediaList");
                DomMedia media = MediaOf(self);
                string query = MediaText.Write(ReadCss(Text(realm, arguments[0])));
                if (!media.Queries.Contains(query))
                    media.Text = string.Join(", ", media.Queries.Append(query));
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "deleteMedium",
            1,
            static (realm, self, arguments) =>
            {
                RequireArguments(arguments, 1, "deleteMedium", "MediaList");
                DomMedia media = MediaOf(self);
                string query = MediaText.Write(ReadCss(Text(realm, arguments[0])));
                if (!media.Queries.Contains(query))
                    throw Of(realm).Error("NotFoundError", "deleteMedium", "MediaList", $"Failed to delete '{query}'.");
                media.Text = string.Join(", ", media.Queries.Where(other => other != query));
                return JsValue.Undefined;
            }
        );
    }

    private static DomMedia MediaOf(JsValue self) =>
        self.ObjectOrNull as DomMedia ?? throw JsException.Type("Illegal invocation");

    // Rules.

    private static DomRule RuleThis(JsValue self) => self.ObjectOrNull as DomRule ?? throw JsException.Type("Illegal invocation");

    private void AddRules()
    {
        (string Name, int Value)[] types =
        [
            ("STYLE_RULE", 1),
            ("CHARSET_RULE", 2),
            ("IMPORT_RULE", 3),
            ("MEDIA_RULE", 4),
            ("FONT_FACE_RULE", 5),
            ("PAGE_RULE", 6),
            ("KEYFRAMES_RULE", 7),
            ("KEYFRAME_RULE", 8),
            ("MARGIN_RULE", 9),
            ("NAMESPACE_RULE", 10),
            ("COUNTER_STYLE_RULE", 11),
            ("SUPPORTS_RULE", 12),
        ];
        var p = new JsObject(Realm.ObjectPrototype);
        NativeFunction rule = Interface("CSSRule", p, null, null);
        AddConstants(rule, types);
        AddConstants(p, types);
        Getter(p, "type", static (_, self, _) => TypeOf(RuleThis(self).Kind));
        Getter(
            p,
            "cssText",
            static (_, self, _) =>
                RuleText.Of(RuleThis(self).Rule, RuleThis(self).Parent?.Rule, RuleThis(self).Dom.Document.IsQuirksMode),
            static (_, _, _) => JsValue.Undefined
        );
        Getter(p, "parentRule", static (_, self, _) => RuleThis(self).Parent?.AsValue() ?? JsValue.Null);
        Getter(p, "parentStyleSheet", static (_, self, _) => RuleThis(self).Sheet?.AsValue() ?? JsValue.Null);

        JsObject group = Kind("CSSGroupingRule", p, null);
        AddGroup(group, "CSSGroupingRule");
        JsObject condition = Kind("CSSConditionRule", group, null);
        Getter(
            condition,
            "conditionText",
            static (_, self, _) => RuleText.PreludeOf((CssAtRule)RuleThis(self).Rule, RuleThis(self).Kind)
        );
        JsObject style = Kind("CSSStyleRule", p, CssRuleKind.Style);
        AddGroup(style, "CSSStyleRule");
        Declared(style);
        Getter(
            style,
            "selectorText",
            static (_, self, _) => RuleText.SelectorOf((CssStyleRule)RuleThis(self).Rule, RuleThis(self).Parent?.Rule),
            static (realm, self, arguments) =>
            {
                DomRule rule = RuleThis(self);
                string text = Text(realm, Argument(arguments, 0));
                List<CssComponentValue> prelude = ReadCss(text);
                var old = (CssStyleRule)rule.Rule;
                if (CssSelector.ParseRule(prelude, AroundOf(rule.Parent?.Rule)) is not null)
                    rule.Change(
                        new CssStyleRule(prelude, old.Declarations, old.Rules, old.Position),
                        RuleTextFactor * (text.Length - CssComponentWriter.Write(old.Prelude).Length)
                    );
                return JsValue.Undefined;
            }
        );
        JsObject media = Kind("CSSMediaRule", condition, CssRuleKind.Media);
        MediaMember(media);
        Kind("CSSSupportsRule", condition, CssRuleKind.Supports);
        JsObject container = Kind("CSSContainerRule", condition, CssRuleKind.Container);
        Getter(container, "containerName", static (_, self, _) => ContainerOf(self).Name);
        Getter(container, "containerQuery", static (_, self, _) => ContainerOf(self).Query);
        JsObject layer = Kind("CSSLayerBlockRule", group, CssRuleKind.LayerBlock);
        Getter(layer, "name", static (_, self, _) => PreludeText(self));
        JsObject layers = Kind("CSSLayerStatementRule", p, CssRuleKind.LayerStatement);
        Getter(
            layers,
            "nameList",
            static (realm, self, _) =>
                new JsArray(
                    realm.ArrayPrototype,
                    [.. RuleText.NamesOf((CssAtRule)RuleThis(self).Rule).Select(static name => (JsValue)name)]
                ).AsValue()
        );
        JsObject scope = Kind("CSSScopeRule", group, CssRuleKind.Scope);
        Getter(scope, "start", static (_, self, _) => ScopeOf(self, 0));
        Getter(scope, "end", static (_, self, _) => ScopeOf(self, 1));
        Kind("CSSStartingStyleRule", group, CssRuleKind.StartingStyle);
        JsObject page = Kind("CSSPageRule", group, CssRuleKind.Page);
        Getter(page, "selectorText", static (_, self, _) => PreludeText(self));
        Declared(page);
        Declared(Kind("CSSFontFaceRule", p, CssRuleKind.FontFace));
        Getter(Kind("CSSCounterStyleRule", p, CssRuleKind.CounterStyle), "name", static (_, self, _) => PreludeText(self));
        Declared(Kind("CSSNestedDeclarations", p, CssRuleKind.Declarations));
        AddImportRule(Kind("CSSImportRule", p, CssRuleKind.Import));
        AddKeyframes(Kind("CSSKeyframesRule", p, CssRuleKind.Keyframes));
        JsObject keyframe = Kind("CSSKeyframeRule", p, CssRuleKind.Keyframe);
        Declared(keyframe);
        Getter(keyframe, "keyText", static (_, self, _) => RuleText.KeyOf((CssStyleRule)RuleThis(self).Rule));
        JsObject space = Kind("CSSNamespaceRule", p, CssRuleKind.Namespace);
        Getter(space, "namespaceURI", static (_, self, _) => RuleText.AddressOf((CssAtRule)RuleThis(self).Rule).Address);
        Getter(
            space,
            "prefix",
            static (_, self, _) =>
                ((CssAtRule)RuleThis(self).Rule)
                    .Prelude.OfType<CssToken>()
                    .FirstOrDefault(static token => token.Kind == CssTokenKind.Ident)
                    ?.Value
                ?? ""
        );
        JsObject property = Kind("CSSPropertyRule", p, CssRuleKind.Property);
        Getter(property, "name", static (_, self, _) => PreludeText(self));
        Getter(property, "syntax", static (_, self, _) => Descriptor(self, "syntax")?.Trim('"') ?? "");
        Getter(property, "inherits", static (_, self, _) => Descriptor(self, "inherits") == "true");
        Getter(
            property,
            "initialValue",
            static (_, self, _) => Descriptor(self, "initial-value") is { } value ? value : JsValue.Null
        );

        JsObject Kind(string name, JsObject parent, CssRuleKind? kind)
        {
            var made = new JsObject(parent);
            Interface(name, made, parent.Get("constructor").AsObject, null);
            if (kind is { } known)
                _rulePrototypes[known] = made;
            return made;
        }

        static string PreludeText(JsValue self) => CssComponentWriter.Write(((CssAtRule)RuleThis(self).Rule).Prelude).Trim();

        static string? Descriptor(JsValue self, string name) =>
            ((CssAtRule)RuleThis(self).Rule).Declarations.LastOrDefault(item => item.Name == name) is { } found
                ? CssComponentWriter.Write(found.Value)
                : null;

        static (string Name, string Query) ContainerOf(JsValue self)
        {
            string text = MediaText.Write(((CssAtRule)RuleThis(self).Rule).Prelude);
            int query = text.IndexOf('(');
            return query <= 0 || text[query - 1] != ' ' ? ("", text) : (text[..query].Trim(), text[query..]);
        }

        static JsValue ScopeOf(JsValue self, int at) =>
            ((CssAtRule)RuleThis(self).Rule).Prelude.OfType<CssSimpleBlock>().ElementAtOrDefault(at) is { } block
                ? CssComponentWriter.Write(block.Contents).Trim()
                : JsValue.Null;
    }

    private static int TypeOf(CssRuleKind kind) =>
        kind switch
        {
            CssRuleKind.Style => 1,
            CssRuleKind.Import => 3,
            CssRuleKind.Media => 4,
            CssRuleKind.FontFace => 5,
            CssRuleKind.Page => 6,
            CssRuleKind.Keyframes => 7,
            CssRuleKind.Keyframe => 8,
            CssRuleKind.Namespace => 10,
            CssRuleKind.CounterStyle => 11,
            CssRuleKind.Supports => 12,
            _ => 0,
        };

    private void Declared(JsObject p) =>
        Getter(
            p,
            "style",
            static (_, self, _) =>
            {
                DomRule rule = RuleThis(self);
                return (
                    rule.Style ??=
                        rule.Rule is CssAtRule
                            ? new DomDescriptors(rule.Dom._stylePrototype, rule.Dom, rule)
                            : new DomStyle(rule.Dom._stylePrototype, rule.Dom, new RuleHome(rule))
                ).AsValue();
            },
            static (realm, self, arguments) =>
            {
                ((DomStyleObject)RuleThis(self).AsValue().AsObject.Get("style").AsObject).CssText = Text(
                    realm,
                    Argument(arguments, 0)
                );
                return JsValue.Undefined;
            }
        );

    private void MediaMember(JsObject p) =>
        Getter(
            p,
            "media",
            static (_, self, _) =>
            {
                DomRule rule = RuleThis(self);
                return (
                    rule.Media ??= new DomMedia(
                        rule.Dom._sheetMediaPrototype,
                        rule,
                        () =>
                            rule.Kind == CssRuleKind.Import
                                ? ImportMedia(rule)
                                : RuleText.PreludeOf((CssAtRule)rule.Rule, rule.Kind),
                        text =>
                        {
                            if (rule.Kind != CssRuleKind.Media)
                                return;
                            var old = (CssAtRule)rule.Rule;
                            rule.Change(
                                new CssAtRule(old.Name, ReadCss(text), old.HasBlock, old.Declarations, old.Rules, old.Position),
                                RuleTextFactor * (text.Length - CssComponentWriter.Write(old.Prelude).Length)
                            );
                        }
                    )
                ).AsValue();
            },
            static (realm, self, arguments) =>
            {
                ((DomMedia)RuleThis(self).AsValue().AsObject.Get("media").AsObject).Text = TextOrEmpty(
                    realm,
                    Argument(arguments, 0)
                );
                return JsValue.Undefined;
            }
        );

    // What an import says of its media, behind the layer and the support it asks for.
    private static string ImportMedia(DomRule rule)
    {
        IReadOnlyList<CssComponentValue> rest = RuleText.AddressOf((CssAtRule)rule.Rule).Behind;
        return MediaText.Write([
            .. rest.SkipWhile(static value =>
                value
                    is CssToken { Kind: CssTokenKind.Whitespace }
                        or CssToken { Kind: CssTokenKind.Ident, Value: "layer" }
                        or CssFunction { Name: "layer" or "supports" }
            ),
        ]);
    }

    private void AddImportRule(JsObject p)
    {
        Getter(p, "href", static (_, self, _) => RuleText.AddressOf((CssAtRule)RuleThis(self).Rule).Address);
        MediaMember(p);
        Getter(p, "styleSheet", static (_, _, _) => JsValue.Null);
        Getter(
            p,
            "layerName",
            static (_, self, _) =>
                RuleText
                    .AddressOf((CssAtRule)RuleThis(self).Rule)
                    .Behind.Select(static value =>
                        value is CssFunction { Name: "layer" } named ? CssComponentWriter.Write(named.Arguments)
                        : value is CssToken { Kind: CssTokenKind.Ident, Value: "layer" } ? ""
                        : null
                    )
                    .FirstOrDefault(static name => name is not null)
                    is { } layer
                    ? layer
                    : JsValue.Null
        );
    }

    private void AddKeyframes(JsObject p)
    {
        Getter(p, "name", static (_, self, _) => CssComponentWriter.Write(((CssAtRule)RuleThis(self).Rule).Prelude).Trim());
        Getter(p, "cssRules", static (realm, self, _) => Of(realm).ListOf(RuleThis(self)).AsValue());
        Getter(p, "length", static (realm, self, _) => Of(realm).ListOf(RuleThis(self)).Count);
        Method(
            p,
            "appendRule",
            1,
            static (realm, self, arguments) =>
            {
                RequireArguments(arguments, 1, "appendRule", "CSSKeyframesRule");
                DomRule rule = RuleThis(self);
                string text = Text(realm, arguments[0]);
                if (ReadKeyframe(text) is not { } added)
                    return JsValue.Undefined;
                IReadOnlyList<CssRule> children = ScriptedRules.ChildrenOf(rule.Rule);
                Heap.Step(1 + children.Count / 8);
                rule.Change(ScriptedRules.WithChildren(rule.Rule, [.. children, added]), RuleTextFactor * text.Length);
                return JsValue.Undefined;
            }
        );
        Method(
            p,
            "findRule",
            1,
            static (realm, self, arguments) =>
            {
                RequireArguments(arguments, 1, "findRule", "CSSKeyframesRule");
                DomRule rule = RuleThis(self);
                return rule.Sheet is { } sheet && Find(rule, Text(realm, arguments[0])) is { } found
                    ? sheet.Wrap(found, rule).AsValue()
                    : JsValue.Null;
            }
        );
        Method(
            p,
            "deleteRule",
            1,
            static (realm, self, arguments) =>
            {
                RequireArguments(arguments, 1, "deleteRule", "CSSKeyframesRule");
                DomRule rule = RuleThis(self);
                if (Find(rule, Text(realm, arguments[0])) is not { } found)
                    return JsValue.Undefined;
                rule.Sheet?.Forget(found);
                rule.Change(
                    ScriptedRules.WithChildren(
                        rule.Rule,
                        [.. ScriptedRules.ChildrenOf(rule.Rule).Where(child => !ReferenceEquals(child, found))]
                    )
                );
                return JsValue.Undefined;
            }
        );

        static CssRule? ReadKeyframe(string text)
        {
            ChargeCss(text);
            Heap.Allocate(RuleTextFactor * text.Length);
            return StyleSheet.Parse(text).Rules is [CssStyleRule only] ? only : null;
        }

        static CssStyleRule? Find(DomRule keyframes, string key)
        {
            string wanted = RuleText.KeyOf(new CssStyleRule(ReadCss(key), [], [], default));
            return ScriptedRules
                .ChildrenOf(keyframes.Rule)
                .OfType<CssStyleRule>()
                .LastOrDefault(rule => RuleText.KeyOf(rule) == wanted);
        }
    }

    internal DomRuleList ListOf(DomRule rule) => rule.List ??= new DomRuleList(_ruleListPrototype, rule.Sheet, rule);

    // cssRules, insertRule and deleteRule of a rule that has others in it.
    private void AddGroup(JsObject p, string type)
    {
        Getter(p, "cssRules", static (realm, self, _) => Of(realm).ListOf(RuleThis(self)).AsValue());
        Method(
            p,
            "insertRule",
            1,
            (realm, self, arguments) =>
            {
                RequireArguments(arguments, 1, "insertRule", type);
                DomBindings dom = Of(realm);
                DomRule rule = RuleThis(self);
                string text = Text(realm, arguments[0]);
                uint index = Index(realm, Argument(arguments, 1));
                IReadOnlyList<CssRule> children = ScriptedRules.ChildrenOf(rule.Rule);
                if (index > children.Count)
                    throw dom.BadIndex("insertRule", type, index, children.Count);
                if (ReadRule(text, rule.Rule) is not { } added)
                    throw dom.Error("SyntaxError", "insertRule", type, $"Failed to parse the rule '{RuntimeIssues.Cut(text)}'.");
                // Whatever walks the rules goes down with them, on a stack that holds what the parser lets through.
                int depth = ScriptedRules.DepthOf(added);
                for (DomRule? at = rule; at is not null; at = at.Parent)
                    depth++;
                if (depth > CssLimits.Default.MaxNesting)
                    throw dom.Error("HierarchyRequestError", "insertRule", type, "Failed to insert the rule.");
                Heap.Step(1 + children.Count / 8);
                rule.Change(
                    ScriptedRules.WithChildren(rule.Rule, [.. children.Take((int)index), added, .. children.Skip((int)index)]),
                    RuleTextFactor * text.Length
                );
                return index;
            }
        );
        Method(
            p,
            "deleteRule",
            1,
            (realm, self, arguments) =>
            {
                RequireArguments(arguments, 1, "deleteRule", type);
                DomRule rule = RuleThis(self);
                uint index = Index(realm, arguments[0]);
                IReadOnlyList<CssRule> children = ScriptedRules.ChildrenOf(rule.Rule);
                if (index >= children.Count)
                    throw Of(realm).BadIndex("deleteRule", type, index, children.Count - 1);
                Heap.Step(1 + children.Count / 8);
                rule.Sheet?.Forget(children[(int)index]);
                rule.Change(
                    ScriptedRules.WithChildren(rule.Rule, [.. children.Take((int)index), .. children.Skip((int)index + 1)])
                );
                return JsValue.Undefined;
            }
        );
    }

    // Adopted sheets.

    private JsArray AdoptedSheets(HtmlNode tree)
    {
        DomNode wrapper = WrapperFor(tree);
        if (wrapper.AdoptedSheets is not { } known)
        {
            Heap.Allocate(Heap.ObjectBytes);
            wrapper.AdoptedSheets = known = SheetArray(Page.Styles.AdoptedBy(tree));
        }
        // What the script does to it counts from the end of its task on, or as soon as a style is asked for.
        if (_adopting.Count == 0)
        {
            Page.Styles.Adopting = () => ReadAdopted(_adopting);
            Realm.Enqueue(new AdoptingJob(this));
        }
        if (_adopting.Count == 0 || !ReferenceEquals(_adopting[^1], tree))
        {
            Heap.Allocate(IntPtr.Size);
            _adopting.Add(tree);
        }
        return known;
    }

    private DomNode WrapperFor(HtmlNode node) => (DomNode)Wrap(node).AsObject;

    private JsArray SheetArray(IReadOnlyList<ScriptedSheet> sheets) =>
        new(Realm.ArrayPrototype, [.. sheets.Select(sheet => Wrap(sheet).AsValue())]);

    private List<ScriptedSheet> SheetsIn(JsValue given, string type)
    {
        string failed = $"Failed to set the 'adoptedStyleSheets' property on '{type}': ";
        if (given.ObjectOrNull?.Get(Realm.SymbolIterator).ObjectOrNull is not JsFunction iterate)
            throw JsException.Type(failed + "The provided value cannot be converted to a sequence.");
        var sheets = new List<ScriptedSheet>();
        IteratorRecord
            .From(Realm, given, iterate)
            .ForEach(value =>
            {
                Heap.Allocate(IntPtr.Size);
                if (value.ObjectOrNull is not DomStyleSheet sheet)
                    throw JsException.Type(failed + "Failed to convert value to 'CSSStyleSheet'.");
                if (!sheet.IsConstructed)
                    throw Realm.DomException("NotAllowedError", failed + "Can't adopt non-constructed stylesheets.");
                if (!ReferenceEquals(sheet.Dom, this))
                    throw Realm.DomException(
                        "NotAllowedError",
                        failed + "Sharing constructed stylesheets in multiple documents is not allowed"
                    );
                sheets.Add(sheet.Sheet);
            });
        return sheets;
    }

    private void Adopt(HtmlNode tree, List<ScriptedSheet> sheets)
    {
        if (sheets.Count > 0 && (tree as HtmlDocument ?? tree.OwnerDocument) is { Inert: not null })
            throw Realm.DomException(
                "NotAllowedError",
                "Failed to set the 'adoptedStyleSheets' property on 'Document': Sharing constructed stylesheets in multiple documents is not allowed"
            );
        WrapperFor(tree).AdoptedSheets = null;
        if (tree is HtmlDocument { Inert: not null })
            return;
        if (!Page.Styles.AdoptedBy(tree).SequenceEqual(sheets))
            Page.Styles.Adopt(tree, sheets);
    }

    // A script may have changed an array it was given.
    private void ReadAdopted(List<HtmlNode> trees)
    {
        foreach (HtmlNode tree in trees)
        {
            if (WrapperFor(tree).AdoptedSheets is not { } array)
                continue;
            var sheets = new List<ScriptedSheet>();
            // To the first place without an item: a script sets the length to what it likes.
            for (uint i = 0; i < array.Length && array.TryGetDense(i, out JsValue value); i++)
            {
                Heap.Step();
                if (value.ObjectOrNull is DomStyleSheet { IsConstructed: true } sheet && ReferenceEquals(sheet.Dom, this))
                    sheets.Add(sheet.Sheet);
            }
            if (!Page.Styles.AdoptedBy(tree).SequenceEqual(sheets))
                Page.Styles.Adopt(tree, sheets);
        }
    }

    private void TraceSheets(HeapTracer tracer)
    {
        tracer.Visit(_documentSheets);
        TraceWrappers(tracer, Page.Styles.Adopted);
        TraceWrappers(tracer, Page.Styles.ScriptedSheets);
        foreach (HtmlNode tree in _adopting)
            TraceTree(tracer, tree);
    }

    internal void TraceWrappers(HeapTracer tracer, IEnumerable<ScriptedSheet> sheets)
    {
        foreach (ScriptedSheet sheet in sheets)
            if (_sheets.TryGetValue(sheet, out DomStyleSheet? wrapper))
                tracer.Visit(wrapper);
    }

    private sealed class AdoptingJob(DomBindings dom) : Microtask(Heap.ObjectBytes)
    {
        public override void Run(Realm realm)
        {
            dom.Page.Styles.Adopting = null;
            dom.ReadAdopted(dom._adopting);
            dom._adopting.Clear();
        }

        internal override void Trace(HeapTracer tracer) => tracer.Add(Heap.ObjectBytes);
    }
}
