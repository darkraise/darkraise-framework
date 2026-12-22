namespace Darkraise.Text.Html.Parsing;

/// <summary>
/// Defines the insertion mode states used by the HTML5 tree construction algorithm.
/// Each value corresponds to one of the named insertion modes described in the
/// WHATWG HTML specification (https://html.spec.whatwg.org/#the-insertion-mode).
/// </summary>
internal enum InsertionMode
{
    /// <summary>
    /// The initial insertion mode. The parser has not yet seen any tokens.
    /// </summary>
    Initial,

    /// <summary>
    /// Processing has begun but no <c>&lt;html&gt;</c> element has been inserted yet.
    /// </summary>
    BeforeHtml,

    /// <summary>
    /// An <c>&lt;html&gt;</c> element is open; the parser is waiting for the <c>&lt;head&gt;</c> element.
    /// </summary>
    BeforeHead,

    /// <summary>
    /// A <c>&lt;head&gt;</c> element is open and its content is being processed.
    /// </summary>
    InHead,

    /// <summary>
    /// Inside a <c>&lt;noscript&gt;</c> element that is itself inside a <c>&lt;head&gt;</c> element,
    /// with scripting disabled.
    /// </summary>
    InHeadNoscript,

    /// <summary>
    /// The <c>&lt;head&gt;</c> element has been closed and the parser is waiting for the <c>&lt;body&gt;</c>.
    /// </summary>
    AfterHead,

    /// <summary>
    /// Inside the <c>&lt;body&gt;</c> element; the primary content insertion mode.
    /// </summary>
    InBody,

    /// <summary>
    /// Processing the text of an element that the tokenizer reads as one text token (e.g. <c>&lt;script&gt;</c>,
    /// <c>&lt;style&gt;</c>, <c>&lt;title&gt;</c> or <c>&lt;textarea&gt;</c>).
    /// </summary>
    Text,

    /// <summary>
    /// Inside a <c>&lt;table&gt;</c> element.
    /// </summary>
    InTable,

    /// <summary>
    /// Accumulating character tokens that were encountered inside a table context.
    /// </summary>
    InTableText,

    /// <summary>
    /// Inside a <c>&lt;caption&gt;</c> element.
    /// </summary>
    InCaption,

    /// <summary>
    /// Inside a <c>&lt;colgroup&gt;</c> element.
    /// </summary>
    InColumnGroup,

    /// <summary>
    /// Inside a table section element: <c>&lt;thead&gt;</c>, <c>&lt;tbody&gt;</c>, or <c>&lt;tfoot&gt;</c>.
    /// </summary>
    InTableBody,

    /// <summary>
    /// Inside a <c>&lt;tr&gt;</c> element.
    /// </summary>
    InRow,

    /// <summary>
    /// Inside a <c>&lt;td&gt;</c> or <c>&lt;th&gt;</c> element.
    /// </summary>
    InCell,

    /// <summary>
    /// Inside a <c>&lt;select&gt;</c> element.
    /// </summary>
    InSelect,

    /// <summary>
    /// Inside a <c>&lt;select&gt;</c> element that is itself nested inside a table.
    /// </summary>
    InSelectInTable,

    /// <summary>
    /// The <c>&lt;body&gt;</c> element has been closed but the document has not ended.
    /// </summary>
    AfterBody,

    /// <summary>
    /// Inside a <c>&lt;frameset&gt;</c> element.
    /// </summary>
    InFrameset,

    /// <summary>
    /// The <c>&lt;frameset&gt;</c> element has been closed.
    /// </summary>
    AfterFrameset,

    /// <summary>
    /// After the end tag for the <c>&lt;html&gt;</c> element following <see cref="AfterBody"/>.
    /// </summary>
    AfterAfterBody,

    /// <summary>
    /// After the end tag for the <c>&lt;html&gt;</c> element following <see cref="AfterFrameset"/>.
    /// </summary>
    AfterAfterFrameset,

    /// <summary>
    /// Inside a <c>&lt;template&gt;</c> element, before its content shows which mode it needs.
    /// </summary>
    InTemplate,
}
