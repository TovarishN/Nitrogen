namespace Nitrogen.Grammar;

// An inline syntax call is resolved within the lexical owner. It produces a node
// but never becomes a separately callable grammar rule or a memoization boundary.
internal sealed record InlineLexicalExpr(string KindName, Expr Body, GrammarSpan Span) : Expr(Span);

internal static class LexicalRules
{
    internal static IReadOnlyList<Expr> Elements(Expr body) =>
        body is SequenceExpr sequence ? sequence.Items : new[] { body };

    internal static IReadOnlyList<Expr> ShapeElements(Expr body)
    {
        var elements = Elements(body);
        if (!elements.Any(element => element is BoundedExpr)) return elements;

        var fields = new List<Expr>();
        foreach (var element in elements)
        {
            if (element is BoundedExpr bounded) fields.AddRange(Elements(bounded.Body));
            else fields.Add(element);
        }
        return fields;
    }

    internal static List<ModuleDecl> Prepare(List<ModuleDecl> modules, ICollection<GrammarDiagnostic> diagnostics)
    {
        if (!modules.Any(module => Bodies(module).Any(body => FindBlock(body) is not null)))
            return modules;

        var analysis = new GrammarAnalysis(modules);
        return modules.Select(module => module with
        {
            Rules = module.Rules.Select(rule => rule switch
            {
                TokenRule token => token with { Body = RejectOutsideOwner(token.Body, module) },
                SyntaxRule syntax => syntax with { Body = Owner(syntax.Name, syntax.Body, module, null) },
                ExtensibleRule point => point with
                {
                    Alternatives = point.Alternatives.Select(alternative => Alternative(alternative, module, module.Name)).ToArray(),
                },
                _ => rule,
            }).ToArray(),
            Extends = module.Extends.Select(extend =>
            {
                string? inherited = analysis.Resolve(extend.Target, extend.Span, module, null)?.Module.Name;
                return extend with
                {
                    Alternatives = extend.Alternatives.Select(alternative => Alternative(alternative, module, inherited)).ToArray(),
                };
            }).ToArray(),
        }).ToList();

        Alternative Alternative(Alternative alternative, ModuleDecl module, string? inherited) =>
            alternative with { Body = Owner(alternative.Name, alternative.Body, module, inherited) };

        Expr Owner(string name, Expr body, ModuleDecl module, string? inherited) =>
            body is LexicalBlockExpr block
                ? new Binder(name, module, inherited, analysis, diagnostics).Bind(block)
                : RejectOutsideOwner(body, module);

        Expr RejectOutsideOwner(Expr body, ModuleDecl module)
        {
            if (FindBlock(body) is { } block)
                diagnostics.Add(Error("a lexical block must be the whole body of a syntax rule or alternative", block.Span, module));
            return body;
        }
    }

    static IEnumerable<Expr> Bodies(ModuleDecl module) =>
        module.Rules.SelectMany(rule => rule switch
        {
            TokenRule token => new[] { token.Body },
            SyntaxRule syntax => new[] { syntax.Body },
            ExtensibleRule point => point.Alternatives.Select(a => a.Body),
            _ => Array.Empty<Expr>(),
        }).Concat(module.Extends.SelectMany(extend => extend.Alternatives.Select(a => a.Body)));

    static LexicalBlockExpr? FindBlock(Expr expr) =>
        expr as LexicalBlockExpr ?? GrammarExtraction.Children(expr).Select(FindBlock).FirstOrDefault(block => block is not null);

    static GrammarDiagnostic Error(string message, GrammarSpan span, ModuleDecl module) =>
        new(GrammarCodes.LexicalBlock, GrammarSeverity.Error, message, span, module.Name);

    sealed class Binder
    {
        readonly string _owner;
        readonly ModuleDecl _module;
        readonly string? _inherited;
        readonly GrammarAnalysis _analysis;
        readonly ICollection<GrammarDiagnostic> _diagnostics;
        readonly Dictionary<string, LexicalDeclaration> _locals = new(StringComparer.Ordinal);
        readonly Dictionary<string, Expr> _boundLocals = new(StringComparer.Ordinal);
        readonly HashSet<string> _active = new(StringComparer.Ordinal);
        readonly HashSet<string> _widths = new(StringComparer.Ordinal);

        internal Binder(string owner, ModuleDecl module, string? inherited, GrammarAnalysis analysis,
            ICollection<GrammarDiagnostic> diagnostics)
        {
            _owner = owner;
            _module = module;
            _inherited = inherited;
            _analysis = analysis;
            _diagnostics = diagnostics;
        }

        internal LexicalBlockExpr Bind(LexicalBlockExpr block)
        {
            foreach (var declaration in block.Declarations)
            {
                if (_locals.ContainsKey(declaration.Name.Name))
                    Report($"duplicate local declaration '{declaration.Name.Name}'", declaration.Name.Span);
                else
                    _locals.Add(declaration.Name.Name, declaration);
            }

            var elements = Elements(block.Body);
            var head = new List<Expr>();
            int next = 0;
            while (next < elements.Count && Bare(elements[next]) is CaptureRunExpr capture)
            {
                if (capture.Minimum is < 1 or > int.MaxValue)
                    Report("a capture minimum must be between 1 and Int32.MaxValue", capture.Span);
                if (!_widths.Add(capture.Width.Name))
                    Report($"duplicate captured width '{capture.Width.Name}'", capture.Width.Span);
                head.Add(elements[next++]);
            }

            foreach (var declaration in _locals.Values)
                BindLocal(declaration);

            var checkedElements = head.Concat(elements.Skip(next).Select(BindDirect)).ToArray();
            var body = block.Body is SequenceExpr sequence ? sequence with { Items = checkedElements } : checkedElements[0];
            return block with
            {
                Body = body,
                Declarations = _locals.Values.Where(declaration => declaration.IsSyntax)
                    .Select(declaration => declaration with { Body = _boundLocals[declaration.Name.Name] }).ToArray(),
            };
        }

        Expr BindLocal(LexicalDeclaration declaration)
        {
            string name = declaration.Name.Name;
            if (_boundLocals.TryGetValue(name, out var bound)) return bound;
            if (!_active.Add(name))
            {
                Report($"cyclic lexical declaration '{name}'", declaration.Name.Span);
                return new AnyCharExpr(declaration.Name.Span);
            }
            if (declaration.IsSyntax && declaration.Body is SequenceExpr sequence)
                bound = sequence with { Items = sequence.Items.Select(BindDirect).ToArray() };
            else
                bound = declaration.IsSyntax ? BindDirect(declaration.Body) : BindExpr(declaration.Body);
            _active.Remove(name);
            _boundLocals.Add(name, bound);
            return bound;
        }

        Expr BindDirect(Expr expr)
        {
            if (expr is not BoundedExpr group) return BindExpr(expr);
            if (!_module.Boundaries.Any(boundary => boundary.Name.Name == group.Boundary.Name))
                Report($"unknown boundary '{group.Boundary.Name}'", group.Boundary.Span);

            var elements = Elements(group.Body);
            if (elements.Count == 0)
                Report("a bounded group must begin with a required parse call", group.Span);
            for (int i = 0; i < elements.Count; i++)
            {
                var field = Bare(elements[i]);
                if (i > 0 && field is RepeatExpr { Kind: RepeatKind.Optional } optional)
                    field = Bare(optional.Inner);
                if (field is not LexicalBoundaryExpr { Kind: LexicalBoundary.Parse })
                    Report(i == 0 ? "a bounded group must begin with a required parse call"
                        : "a bounded group contains only required or optional parse calls", elements[i].Span);
            }

            return group with { Body = BindExpr(group.Body) };
        }

        Expr BindExpr(Expr expr)
        {
            switch (expr)
            {
                case BoundedExpr group:
                    Report("bounded groups must be direct, unlabelled elements of the match or inline syntax body", group.Span);
                    return group;
                case CaptureRunExpr capture:
                    Report("captures must be initial elements of the match sequence", capture.Span);
                    return capture;
                case MatchRunExpr run:
                    if (!_widths.Contains(run.Width.Name))
                        Report($"unknown captured width '{run.Width.Name}'", run.Width.Span);
                    return run;
                case LexicalBlockExpr nested:
                    Report("a lexical block cannot contain another lexical block", nested.Span);
                    return nested;
                case LexicalBoundaryExpr { Kind: LexicalBoundary.Parse, Inner: ReferenceExpr rule } parse:
                    CheckReference(rule, requiresSyntax: true);
                    return parse;
                case LexicalBoundaryExpr boundary:
                {
                    var inner = BindExpr(boundary.Inner);
                    if (boundary.Kind == LexicalBoundary.Text)
                    {
                        if (ContainsParse(inner))
                            Report("text cannot call a syntax rule", boundary.Span);
                    }
                    return boundary with { Inner = inner };
                }
                case ReferenceExpr reference when _locals.TryGetValue(reference.Name, out var local):
                {
                    var body = BindLocal(local);
                    return local.IsSyntax
                        ? new InlineLexicalExpr(KindName(_owner, local.Name.Name), body, reference.Span)
                        : body;
                }
                case ReferenceExpr reference:
                    CheckReference(reference, requiresSyntax: false);
                    return reference;
                case SequenceExpr sequence:
                    return sequence with { Items = sequence.Items.Select(BindExpr).ToArray() };
                case ChoiceExpr choice:
                    return choice with { Alternatives = choice.Alternatives.Select(BindExpr).ToArray() };
                case LabeledExpr labeled:
                    return labeled with { Inner = BindExpr(labeled.Inner) };
                case RepeatExpr repeat:
                    return repeat with { Inner = BindExpr(repeat.Inner) };
                case SeparatedListExpr list:
                    return list with { Item = BindExpr(list.Item), Separator = BindExpr(list.Separator) };
                case PredicateExpr predicate:
                    return predicate with { Inner = BindExpr(predicate.Inner) };
                case LiteralExpr or CharClassExpr or AnyCharExpr:
                    return expr;
                default:
                    Report("expression is not supported inside a lexical block", expr.Span);
                    return expr;
            }
        }

        static bool ContainsParse(Expr expr) => expr is LexicalBoundaryExpr { Kind: LexicalBoundary.Parse }
            || GrammarExtraction.Children(expr).Any(ContainsParse);

        void CheckReference(ReferenceExpr reference, bool requiresSyntax)
        {
            var resolved = _analysis.Resolve(reference.Name, reference.Span, _module, _inherited);
            if (resolved is null)
                Report($"unknown rule '{reference.Name}'", reference.Span);
            else if (requiresSyntax == (resolved.Rule is TokenRule))
                Report(requiresSyntax ? "parse requires a syntax rule or extension point" : "a syntax rule in a lexical block requires parse",
                    reference.Span);
        }

        void Report(string message, GrammarSpan span) => _diagnostics.Add(Error(message, span, _module));
    }

    internal static string KindName(string owner, string local) => owner + "_" + local;
    internal static Expr Bare(Expr expr)
    {
        while (expr is LabeledExpr label) expr = label.Inner;
        return expr;
    }
}
