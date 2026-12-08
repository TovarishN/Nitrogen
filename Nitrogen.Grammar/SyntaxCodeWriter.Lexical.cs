using System.Text;

namespace Nitrogen.Grammar;

internal sealed partial class SyntaxCodeWriter
{
    void WriteLexicalBlock(StringBuilder output, string method, LexicalBlockExpr block, string? nodeKind,
        ModuleDecl module, string? implicitModule, string? category = null)
    {
        var scope = new LexicalCode(this, module, implicitModule, block);
        string body = method + "Lexical";
        output.Append($"    static bool {method}(ref ParserState s)\n    {{\n");
        if (category is not null)
            output.Append($"        if (s.TryHole({CSharpText.Literal(category)})) return true;\n");
        output.Append($"        return s.ParseStrict(&{body});\n    }}\n\n")
            .Append($"    static bool {body}(ref ParserState s)\n    {{\n")
            .Append("        var start = s.Mark();\n        s.SkipTrivia();\n");
        if (nodeKind is not null)
            output.Append($"        s.Open({nodeKind});\n");
        foreach (var item in LexicalRules.Elements(block.Body))
        {
            if (LexicalRules.Bare(item) is CaptureRunExpr capture)
            {
                string width = scope.Width(capture.Width.Name);
                output.Append($"        int {width} = s.MeasureRun({CSharpText.CharLiteral(capture.Character)});\n")
                    .Append($"        if ({width} < {capture.Minimum}) return Fail(ref s, start);\n")
                    .Append($"        s.PushLeaf(SyntaxKinds.Literal, s.Position + {width});\n");
            }
            else
                output.Append($"        if (!{scope.Call(item)}) return Fail(ref s, start);\n");
        }
        if (nodeKind is not null)
            output.Append("        s.Close();\n");
        output.Append("        return true;\n    }\n\n");
    }

    sealed class LexicalCode
    {
        readonly SyntaxCodeWriter _writer;
        readonly ModuleDecl _module;
        readonly string? _implicitModule;
        readonly Dictionary<string, string> _widths = new(StringComparer.Ordinal);
        readonly Dictionary<string, string> _locals = new(StringComparer.Ordinal);
        readonly string _parameters;
        readonly string _arguments;

        internal LexicalCode(SyntaxCodeWriter writer, ModuleDecl module, string? implicitModule, LexicalBlockExpr block)
        {
            _writer = writer;
            _module = module;
            _implicitModule = implicitModule;
            foreach (var item in LexicalRules.Elements(block.Body))
                if (LexicalRules.Bare(item) is CaptureRunExpr capture)
                    _widths.Add(capture.Width.Name, "width" + _widths.Count);
            _arguments = string.Concat(_widths.Values.Select(width => ", " + width));
            _parameters = string.Concat(_widths.Values.Select(width => ", int " + width));
        }

        internal string Width(string name) => _widths[name];

        internal string Call(Expr expr)
        {
            expr = LexicalRules.Bare(expr);
            if (expr is LiteralExpr literal)
                return $"s.MatchLiteral({CSharpText.Literal(literal.Value)})";
            if (expr is ReferenceExpr or CharClassExpr or AnyCharExpr)
                return _writer.Element(expr, _module, _implicitModule, 0);
            if (expr is InlineLexicalExpr local && _locals.TryGetValue(local.KindName, out string? known))
                return known + "(ref s" + _arguments + ")";

            string name = "MatchLexical" + (++_writer._counter);
            if (expr is InlineLexicalExpr declaration)
                _locals.Add(declaration.KindName, name);
            var code = new StringBuilder();
            Write(code, expr);
            _writer._helpers.Append($"    static bool {name}(ref ParserState s{_parameters})\n    {{\n{code}    }}\n\n");
            return name + "(ref s" + _arguments + ")";
        }

        void Write(StringBuilder code, Expr expr)
        {
            switch (expr)
            {
                case MatchRunExpr run:
                    WriteRun(code, run);
                    break;
                case BoundedExpr bounded:
                    WriteBounded(code, bounded);
                    break;
                case LexicalBoundaryExpr boundary:
                    WriteBoundary(code, boundary);
                    break;
                case InlineLexicalExpr local:
                    WriteSequence(code, local.Body, $"{_writer._info.KindsName}.{CSharpText.Identifier(local.KindName)}");
                    break;
                case SequenceExpr sequence:
                    WriteSequence(code, sequence, "SyntaxKinds.Group");
                    break;
                case ChoiceExpr choice:
                    foreach (var alternative in choice.Alternatives)
                    {
                        code.Append($"        if ({Call(alternative)})\n        {{\n");
                        if (GrammarContextSyntax.NoNode(alternative))
                            code.Append("            s.PushEmpty();\n");
                        code.Append("            return true;\n        }\n");
                    }
                    code.Append("        return false;\n");
                    break;
                case PredicateExpr predicate:
                    code.Append("        var start = s.Mark();\n")
                        .Append($"        bool matched = {Call(predicate.Inner)};\n        s.Reset(start);\n")
                        .Append(predicate.Kind == PredicateKind.Not ? "        return !matched;\n" : "        return matched;\n");
                    break;
                case RepeatExpr { Kind: RepeatKind.Optional } optional:
                    if (GrammarContextSyntax.NoNode(optional.Inner))
                        code.Append($"        {Call(optional.Inner)};\n        s.PushEmpty();\n");
                    else
                        code.Append($"        if (!{Call(optional.Inner)}) s.PushEmpty();\n");
                    code.Append("        return true;\n");
                    break;
                case RepeatExpr repeat:
                    WriteList(code, repeat.Inner, null, repeat.Kind == RepeatKind.OneOrMore);
                    break;
                case SeparatedListExpr separated:
                    WriteList(code, separated.Item, separated.Separator, separated.AtLeastOne);
                    break;
                default:
                    throw new InvalidOperationException($"Unexpected lexical expression {expr.GetType().Name}");
            }
        }

        void WriteRun(StringBuilder code, MatchRunExpr run)
        {
            string width = Width(run.Width.Name);
            string invalid = run.Mode switch
            {
                RunMode.Exact => $"length != {width}",
                RunMode.Shorter => $"length == 0 || length >= {width}",
                RunMode.Excess => $"length <= {width} || length - {width} >= {width}",
                RunMode.Prefix => $"length < {width} || length - {width} >= {width}",
                _ => throw new InvalidOperationException($"Unexpected run mode {run.Mode}"),
            };
            string consumed = run.Mode switch
            {
                RunMode.Excess => $"(length - {width})",
                RunMode.Prefix => width,
                _ => "length",
            };
            code.Append($"        int length = s.MeasureRun({CSharpText.CharLiteral(run.Character)});\n")
                .Append($"        if ({invalid}) return false;\n")
                .Append($"        s.PushLeaf(SyntaxKinds.Literal, s.Position + {consumed});\n        return true;\n");
        }

        void WriteBounded(StringBuilder code, BoundedExpr group)
        {
            if (_writer._quotationSyntaxOnly)
            {
                code.Append("        return s.RejectBoundedQuotation();\n");
                return;
            }

            int finder = Enumerable.Range(0, _module.Boundaries.Count)
                .First(index => _module.Boundaries[index].Name.Name == group.Boundary.Name);
            string bodyName = "ParseBoundedBody" + (++_writer._counter);
            code.Append($"        return s.ParseBounded(s_boundary{finder}, &{bodyName}, {CSharpText.Literal(group.Boundary.Name)});\n");

            var emitted = new StringBuilder($"    static bool {bodyName}(ref ParserState s)\n    {{\n");
            int optionalIndex = 0;
            foreach (var item in LexicalRules.Elements(group.Body))
            {
                var field = LexicalRules.Bare(item);
                bool optional = field is RepeatExpr;
                if (field is RepeatExpr repeat) field = LexicalRules.Bare(repeat.Inner);
                var call = (LexicalBoundaryExpr)field;
                string match = _writer.Element(call.Inner, _module, _implicitModule, 0);
                if (optional)
                {
                    string mark = "optional" + (++optionalIndex);
                    emitted.Append($"        var {mark} = s.Mark();\n        s.SkipTrivia();\n")
                        .Append($"        if (!{match}) {{ s.Reset({mark}); s.PushEmpty(); }}\n");
                }
                else
                    emitted.Append($"        s.SkipTrivia();\n        if (!{match}) return false;\n");
            }
            _writer._helpers.Append(emitted).Append("        return true;\n    }\n\n");
        }

        void WriteBoundary(StringBuilder code, LexicalBoundaryExpr boundary)
        {
            code.Append("        var start = s.Mark();\n");
            switch (boundary.Kind)
            {
                case LexicalBoundary.Parse:
                    code.Append("        s.SkipTrivia();\n")
                        .Append($"        if (!{_writer.Element(boundary.Inner, _module, _implicitModule, 0)}) return Fail(ref s, start);\n");
                    break;
                case LexicalBoundary.Spaced:
                    code.Append("        s.SkipTrivia();\n")
                        .Append($"        if (!{Call(boundary.Inner)}) return Fail(ref s, start);\n");
                    break;
                case LexicalBoundary.Text:
                    code.Append($"        if (!{Call(boundary.Inner)}) return Fail(ref s, start);\n")
                        .Append("        int end = s.Position;\n        s.Reset(start);\n        s.PushLeaf(SyntaxKinds.Literal, end);\n");
                    break;
            }
            code.Append("        return true;\n");
        }

        void WriteSequence(StringBuilder code, Expr body, string kind)
        {
            code.Append($"        var start = s.Mark();\n        s.Open({kind});\n");
            foreach (var child in LexicalRules.Elements(body))
                code.Append($"        if (!{Call(child)}) return Fail(ref s, start);\n");
            code.Append("        s.Close();\n        return true;\n");
        }

        void WriteList(StringBuilder code, Expr item, Expr? separator, bool requireItem)
        {
            string match = Call(item);
            code.Append("        var start = s.Mark();\n        s.Open(SyntaxKinds.List);\n")
                .Append("        var first = s.Mark();\n")
                .Append($"        if ({match} && s.Position > first.Position)\n        {{\n")
                .Append("            while (true)\n            {\n                var before = s.Mark();\n");
            string next = separator is null ? match : Call(separator) + " && " + match;
            code.Append($"                if ({next} && s.Position > before.Position) continue;\n")
                .Append("                s.Reset(before);\n                break;\n            }\n        }\n");
            if (requireItem)
                code.Append("        else return Fail(ref s, start);\n");
            else
                code.Append("        else s.Reset(first);\n");
            bool collapse = !_writer.MayBeListOrNull(item, _module, _implicitModule, new());
            code.Append($"        s.CloseList({(collapse ? "true" : "false")});\n        return true;\n");
        }
    }
}
