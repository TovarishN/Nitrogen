namespace Nitrogen.Grammar;

public sealed record GrammarFile(EquatableArray<ModuleDecl> Modules, EquatableArray<LanguageDecl> Languages = default);

public sealed record ModuleDecl(
    string Name,
    EquatableArray<UsingDecl> Usings,
    EquatableArray<RuleDecl> Rules,
    EquatableArray<ExtendDecl> Extends,
    GrammarSpan Span,
    EquatableArray<SymbolsDecl> Symbols = default,
    EquatableArray<BuiltinDecl> Builtins = default,
    EquatableArray<SymbolPropertyDecl> SymbolProperties = default,
    EquatableArray<QuoteHelperDecl> Helpers = default,
    EquatableArray<GrammarFunctionDecl> Functions = default,
    EquatableArray<NamedPatternDecl> Patterns = default)
{
    public EquatableArray<NameDecl> Contexts { get; init; }
    public EquatableArray<BoundaryDecl> Boundaries { get; init; }
}

public sealed record BoundaryDecl(NameDecl Name, NameDecl Method, GrammarSpan Span);

public sealed record BoundedExpr(NameDecl Boundary, Expr Body, GrammarSpan Span) : Expr(Span);

/// <summary><c>scan(B)</c>: matches the empty string where boundary finder <c>B</c> reports an end.</summary>
public sealed record ScanExpr(NameDecl Boundary, GrammarSpan Span) : Expr(Span);

public sealed record ContextTestExpr(NameDecl Context, GrammarSpan Span) : Expr(Span);
public sealed record ContextScopeExpr(NameDecl Context, bool Value, Expr Inner, GrammarSpan Span) : Expr(Span);

public sealed record QuoteText(string Text, GrammarSpan Span);
/// <param name="IsDescendant"><c>name: ..Pattern</c>: search at or below the hole for the named pattern.</param>
public sealed record QuoteParameter(NameDecl Name, NameDecl Category, bool IsList, GrammarSpan Span, bool IsDescendant = false);

/// <summary><c>pattern Name : Category = | alt | alt;</c>: ordered alternatives, each with private captures.</summary>
public sealed record NamedPatternDecl(NameDecl Name, NameDecl Category, EquatableArray<NamedPatternAlternativeDecl> Alternatives, GrammarSpan Span);
public sealed record NamedPatternAlternativeDecl(EquatableArray<QuoteParameter> Captures, QuoteText Pattern, GrammarSpan Span);
public sealed record QuoteHelperDecl(NameDecl Name, EquatableArray<QuoteParameter> Parameters,
    NameDecl ReturnCategory, QuoteText Body, GrammarSpan Span)
{
    public QuoteHelperMatch? Match { get; init; }
}
public sealed record QuoteHelperMatch(NameDecl Selector, EquatableArray<QuoteMatchArm> Arms, GrammarSpan Span);
public sealed record QuoteMatchArm(EquatableArray<QuoteParameter> Captures, QuoteText Pattern, QuoteText Result, GrammarSpan Span);
public sealed record QuoteHelperCall(NameDecl Helper, EquatableArray<NameDecl> Arguments, GrammarSpan Span);

/// <summary>
/// <c>function Name(p: Grammar.Int, ...) : Grammar.Rule = let x = V; ... Body;</c> (spec: grammar functions): a pure
/// function evaluated when the grammar is compiled. <see cref="Parameters"/> reuse the quote-helper shape; their
/// categories are <c>Grammar.*</c> types.
/// </summary>
public sealed record GrammarFunctionDecl(NameDecl Name, EquatableArray<QuoteParameter> Parameters, NameDecl ReturnType,
    EquatableArray<LetBinding> Lets, Expr Body, GrammarSpan Span);

/// <summary><c>let Name = Value;</c> in a function body or block.</summary>
public sealed record LetBinding(NameDecl Name, ValueExpr Value, GrammarSpan Span);

/// <summary><c>{ let ...; where Condition : Body }</c>: a comprehension's body, or a grammar fragment used as a value.</summary>
public sealed record FunctionBlock(EquatableArray<LetBinding> Lets, ValueExpr? Where, Expr Body, GrammarSpan Span);

/// <summary>A compile-time value expression of a grammar function (spec: grammar functions).</summary>
public abstract record ValueExpr(GrammarSpan Span);

public sealed record IntValueExpr(long Value, GrammarSpan Span) : ValueExpr(Span);

public sealed record CharValueExpr(char Value, GrammarSpan Span) : ValueExpr(Span);

public sealed record TextValueExpr(string Value, GrammarSpan Span) : ValueExpr(Span);

/// <summary>A parameter, a <c>let</c> or loop variable, or a rule name, possibly qualified.</summary>
public sealed record NameValueExpr(string Name, GrammarSpan Span) : ValueExpr(Span);

/// <summary>A call of a built-in (<c>char</c>, <c>code</c>, <c>upper</c>, <c>lower</c>, <c>length</c>) or a grammar function.</summary>
public sealed record CallValueExpr(NameDecl Name, EquatableArray<ValueExpr> Arguments, GrammarSpan Span) : ValueExpr(Span);

/// <summary><c>-</c>, <c>~</c> or <c>not</c>.</summary>
public sealed record UnaryValueExpr(string Operator, ValueExpr Operand, GrammarSpan Span) : ValueExpr(Span);

public sealed record BinaryValueExpr(string Operator, ValueExpr Left, ValueExpr Right, GrammarSpan Span) : ValueExpr(Span);

public sealed record IfValueExpr(ValueExpr Condition, ValueExpr Then, ValueExpr Else, GrammarSpan Span) : ValueExpr(Span);

/// <summary>A class literal with value bounds; <c>[]</c> is the empty class.</summary>
public sealed record ClassValueExpr(EquatableArray<ValueClassItem> Items, bool Negated, GrammarSpan Span) : ValueExpr(Span);

/// <summary><c>{ Block }</c>: a grammar fragment used as a <c>Grammar.Rule</c> value.</summary>
public sealed record RuleValueExpr(FunctionBlock Block, GrammarSpan Span) : ValueExpr(Span);

/// <summary>A class item whose bounds are values: a character, a name, a call, or a parenthesized value.</summary>
public sealed record ValueClassItem(ValueExpr First, ValueExpr? Last, GrammarSpan Span);

public sealed record UsingDecl(string Module, GrammarSpan Span);

public abstract record RuleDecl(string Name, GrammarSpan Span);

/// <summary>
/// A lexical rule: matches characters with no implicit trivia. A match whose text equals one of
/// <see cref="Except"/> fails (reserved words).
/// </summary>
public sealed record TokenRule(string Name, Expr Body, GrammarSpan Span, EquatableArray<LiteralExpr> Except = default)
    : RuleDecl(Name, Span);

/// <summary>A syntax rule: trivia is skipped between its elements. <see cref="Clauses"/>: binding (issue 237); <see cref="Semantics"/>: issue 239.</summary>
public sealed record SyntaxRule(string Name, Expr Body, GrammarSpan Span, EquatableArray<BindingClause> Clauses = default,
    SemanticsBlock? Semantics = null)
    : RuleDecl(Name, Span);

/// <summary>An extension point; other modules add alternatives with <see cref="ExtendDecl"/>.</summary>
/// <param name="Properties">Properties shared by all its alternatives (issue 239).</param>
public sealed record ExtensibleRule(string Name, EquatableArray<Alternative> Alternatives, GrammarSpan Span,
    EquatableArray<PropertyDecl> Properties = default)
    : RuleDecl(Name, Span);

/// <summary><c>extend syntax Target { ... }</c>; <see cref="Target"/> is the name as written.</summary>
public sealed record ExtendDecl(string Target, EquatableArray<Alternative> Alternatives, GrammarSpan Span);

public enum GrammarAssociativity
{
    Left,
    Right,
}

/// <param name="Name">The alternative's name; <c>""</c> when unnamed and not a single reference.</param>
/// <param name="NameIsImplicit">True when the name was taken from a single-reference body.</param>
/// <param name="Associativity">Null when not written; the generator treats that as left.</param>
/// <param name="Clauses">Binding clauses (issue 237).</param>
/// <param name="Semantics">The alternative's semantics block (issue 239).</param>
/// <param name="IsTransparent">
/// <c>| transparent Name = Element</c>: a prefix alternative with no node of its own; the node its one
/// element yields stands in for it where the extension point was parsed.
/// </param>
public sealed record Alternative(
    string Name,
    bool NameIsImplicit,
    Expr Body,
    int? Precedence,
    GrammarAssociativity? Associativity,
    GrammarSpan Span,
    EquatableArray<BindingClause> Clauses = default,
    SemanticsBlock? Semantics = null,
    bool IsTransparent = false);

public abstract record Expr(GrammarSpan Span);

public sealed record LexicalBlockExpr(EquatableArray<LexicalDeclaration> Declarations, Expr Body, GrammarSpan Span) : Expr(Span);

public sealed record LexicalDeclaration(NameDecl Name, bool IsSyntax, Expr Body, GrammarSpan Span);

public sealed record CaptureRunExpr(NameDecl Width, char Character, long Minimum, GrammarSpan Span) : Expr(Span);

public enum RunMode { Exact, Shorter, Excess, Prefix }

public sealed record MatchRunExpr(char Character, RunMode Mode, NameDecl Width, GrammarSpan Span) : Expr(Span);

public enum LexicalBoundary { Text, Spaced, Parse }

public sealed record LexicalBoundaryExpr(LexicalBoundary Kind, Expr Inner, GrammarSpan Span) : Expr(Span);

public sealed record SequenceExpr(EquatableArray<Expr> Items, GrammarSpan Span) : Expr(Span);

/// <summary>PEG ordered choice <c>a / b</c>.</summary>
public sealed record ChoiceExpr(EquatableArray<Expr> Alternatives, GrammarSpan Span) : Expr(Span);

public sealed record LabeledExpr(string Label, Expr Inner, GrammarSpan Span) : Expr(Span);

public enum RepeatKind
{
    Optional,
    ZeroOrMore,
    OneOrMore,
}

public sealed record RepeatExpr(RepeatKind Kind, Expr Inner, GrammarSpan Span) : Expr(Span);

/// <summary><c>(Item; Separator)*</c> or, with <see cref="AtLeastOne"/>, <c>(Item; Separator)+</c>.</summary>
public sealed record SeparatedListExpr(Expr Item, Expr Separator, bool AtLeastOne, GrammarSpan Span) : Expr(Span);

public sealed record LiteralExpr(string Value, GrammarSpan Span) : Expr(Span);

public readonly record struct CharRange(char First, char Last);

public sealed record CharClassExpr(EquatableArray<CharRange> Ranges, bool Negated, GrammarSpan Span) : Expr(Span);

public sealed record AnyCharExpr(GrammarSpan Span) : Expr(Span);

/// <summary>
/// <c>Name(arguments)</c>: a grammar function call (spec: grammar functions). <see cref="Expansion"/> is the expression the
/// call evaluates to; the expansion stage sets it, and every later stage uses it. Null when evaluation failed.
/// </summary>
public sealed record GrammarCallExpr(NameDecl Name, EquatableArray<ValueExpr> Arguments, GrammarSpan Span, Expr? Expansion = null) : Expr(Span);

/// <summary><c>if Condition then Then else Else</c>; function bodies only.</summary>
public sealed record IfExpr(ValueExpr Condition, Expr Then, Expr Else, GrammarSpan Span) : Expr(Span);

/// <summary><c>choice x in From .. To { Block }</c> or <c>seq ...</c>; without <see cref="To"/>, <see cref="From"/> is text. Function bodies only.</summary>
public sealed record ComprehensionExpr(bool IsChoice, NameDecl Variable, ValueExpr From, ValueExpr? To, FunctionBlock Block, GrammarSpan Span) : Expr(Span);

/// <summary>A character class with a computed bound; function bodies only.</summary>
public sealed record ValueClassExpr(EquatableArray<ValueClassItem> Items, bool Negated, GrammarSpan Span) : Expr(Span);

/// <summary>A rule reference, possibly qualified (<c>Module.Rule</c>).</summary>
public sealed record ReferenceExpr(string Name, GrammarSpan Span) : Expr(Span);

public enum PredicateKind
{
    Not,
    And,
}

/// <summary>PEG lookahead <c>!x</c> / <c>&amp;x</c>; consumes nothing.</summary>
public sealed record PredicateExpr(PredicateKind Kind, Expr Inner, GrammarSpan Span) : Expr(Span);

/// <summary>A name as written, with its span: a symbol kind or a built-in name (issue 237).</summary>
public sealed record NameDecl(string Name, GrammarSpan Span);

/// <summary>An operation input from a field, optionally projecting a repeated field as a sequence.</summary>
public sealed record LoweringArgument(string Name, GrammarSpan Span, NameDecl? SequenceElementType = null,
    bool AsText = false, NameDecl? OptionalElementType = null, bool InferSequence = false, bool OptionalText = false);

/// <summary><c>symbols { kind … }</c>: the symbol kinds a module declares (issue 237).</summary>
public sealed record SymbolsDecl(EquatableArray<NameDecl> Kinds, GrammarSpan Span);

/// <summary>
/// <c>builtin kind [in Rule] { name … }</c>: symbols every project of the language sees (issue 237);
/// with <see cref="Scope"/>, only inside the scopes that rule opens.
/// </summary>
public sealed record BuiltinDecl(NameDecl Kind, EquatableArray<NameDecl> Names, GrammarSpan Span, NameDecl? Scope = null);

public enum BindingClauseKind
{
    Declares,
    References,
    Scope,
    Dynamic,
    Lowers,
    LowersLiteral,
    LowersText,
    LowersSequence,
    LowersValue,
    LowersReference,
    LowersRepeat,
    LowersTemplate,
    LowersExpand,
    Rewrites,
}

/// <summary>A binding clause after a syntax rule or an alternative (issue 237), or a declarative lowering clause (issue 251).</summary>
/// <param name="Kinds">Declares: one kind. References: one or more, in lookup order. Otherwise empty.</param>
/// <param name="Field">A top-level label of the rule's elements, or <c>this</c>; empty for Scope, Dynamic and Lowers.</param>
/// <param name="Optional"><c>references?</c>: counts only when it resolves, and then hides the references inside it.</param>
/// <param name="Export"><c>declares … export</c>: visible project-wide.</param>
/// <param name="FileScope"><c>declares … in file</c>: entered in the current file's root scope, independently of enclosing scopes.</param>
/// <param name="Sequential"><c>declares … sequential</c>: visible after the declaring node, replacing earlier sequential declarations in its scope.</param>
/// <param name="Qualifier"><c>references … in K</c> (issue 239): resolve in the scope of the symbol the nearest enclosing reference of kind K names.</param>
/// <param name="Target">Declares: the <c>type</c> field label or qualified type name; Lowers: the operation ID; LowersLiteral: the literal's type (issue 251); Rewrites: the template text between &lt;[ and ]&gt;, verbatim, with its span.</param>
/// <param name="Arguments">Lowers: the argument field labels, in parameter order (issue 251). LowersTemplate: the parameter list; LowersExpand: the argument list.</param>
public sealed record BindingClause(
    BindingClauseKind Kind,
    EquatableArray<NameDecl> Kinds,
    string Field,
    GrammarSpan FieldSpan,
    bool Optional,
    bool Export,
    GrammarSpan Span,
    NameDecl? Qualifier = null,
    NameDecl? Target = null,
    EquatableArray<LoweringArgument> Arguments = default,
    NameDecl? TypeProperty = null,
    NameDecl? OperationProperty = null,
    NameDecl? InitializerProperty = null,
    bool FileScope = false,
    bool Sequential = false,
    QuoteHelperCall? HelperCall = null);

/// <summary>C# text from a semantics block (issue 239), trimmed at the end; the grammar compiler never parses it.</summary>
public sealed record CodeText(string Text, GrammarSpan Span);

public enum PropertyDirection
{
    Out,
    In,
}

/// <summary><c>out|in [hover] [expected] Name : Type = Default;</c> (issue 239).</summary>
public sealed record PropertyDecl(
    PropertyDirection Direction, NameDecl Name, CodeText Type, CodeText Default, bool Hover, bool Expected, GrammarSpan Span);

/// <summary>
/// <c>symbol property Name for kind|(a | b) : Type = Default;</c>: a property of symbols (issue 239).
/// The default, used for built-ins and when the declaring rule assigns nothing, may read <c>kind</c> and <c>name</c>.
/// </summary>
public sealed record SymbolPropertyDecl(NameDecl Name, EquatableArray<NameDecl> Kinds, CodeText Type, CodeText Default, GrammarSpan Span);

public enum AssignTarget
{
    Self,
    Child,
    Symbol,
}

public abstract record SemanticStatement(GrammarSpan Span);

/// <summary><c>Prop = C#;</c>, <c>Child.Prop = C#;</c> or <c>symbol.Prop = C#;</c> (issue 239).</summary>
/// <param name="Child">The child's name for <see cref="AssignTarget.Child"/>; null otherwise.</param>
public sealed record AssignStatement(AssignTarget Target, NameDecl? Child, NameDecl Property, CodeText Value, GrammarSpan Span)
    : SemanticStatement(Span);

/// <summary><c>check [CODE] condition : message;</c> (issue 239). A message that is a string literal is interpolated.</summary>
public sealed record CheckStatement(NameDecl? Code, CodeText Condition, CodeText Message, GrammarSpan Span, NameDecl? At = null) : SemanticStatement(Span);

/// <summary>A structural match on the current syntax node that reports a diagnostic.</summary>
public sealed record MatchDiagnosticStatement(EquatableArray<QuoteParameter> Captures, QuoteText Pattern,
    NameDecl Code, bool IsWarning, CodeText Message, GrammarSpan Span, MatchContext? Context = null) : SemanticStatement(Span);

/// <summary><c>inside</c>/<c>parent [Category] [captures] &lt;[ … ]&gt;</c>: an ancestor of the matched node must match too.</summary>
/// <param name="Category">The ancestor's category; null means the category of the rule the diagnostic belongs to.</param>
public sealed record MatchContext(bool ParentOnly, NameDecl? Category, EquatableArray<QuoteParameter> Captures, QuoteText Pattern, GrammarSpan Span);

/// <summary>The <c>{ … }</c> after a syntax rule or an alternative (issue 239).</summary>
public sealed record SemanticsBlock(EquatableArray<PropertyDecl> Properties, EquatableArray<SemanticStatement> Statements, GrammarSpan Span);
