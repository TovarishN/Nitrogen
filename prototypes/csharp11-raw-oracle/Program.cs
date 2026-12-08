using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

static string Q(int n) => new('"', n);
static string I(int d, int q, string body) => new string('$', d) + Q(q) + body + Q(q);
static string P(int q, string body) => I(0, q, body);

(string Name, string Expr, bool Valid)[] cases =
[
    ("short content quote run", P(4, "a" + Q(3) + "b"), true),
    ("adjacent quote only run", Q(6), false),
    ("short close", Q(4) + "a" + Q(3), false),
    ("overlong close", Q(3) + "a" + Q(4), false),
    ("multiline CRLF", P(3, "\r\n    a\r\n    "), true),
    ("midline closing delimiter", P(3, "\n    a "), false),
    ("under-indented line", P(3, "\n a\n    "), false),
    ("whitespace content", P(3, "  "), true),
    ("plain UTF-8 suffix", P(3, "café") + "u8", true),
    ("suffix separated by trivia", P(3, "café") + " u8", false),
    ("interpolated UTF-8 suffix", I(1, 3, "{1}") + "u8", false),
    ("excess brace spans", I(2, 4, "left{{{1+2}}}right"), true),
    ("bare closing brace run", I(2, 3, "a}}"), false),
    ("opening brace run at double width", I(2, 3, "{{{{1}}"), false),
    ("nested owners", I(2, 9, "{{" + I(1, 3, "{1+2}") + "}}{{3+4}}"), true),
    ("object initializer next to width-two close", I(2, 3, "{{new C { P = 1}}}"), true),
    ("alignment, format and excess brace", I(2, 3, "{{1+2,8:000}}}"), true),
    ("open braces in raw format", I(2, 3, "{{1:a{b}}"), false),
    ("double quote run in raw format", I(2, 4, "{{1:a" + Q(2) + "b}}"), false),
    ("single quote character in raw format", I(2, 4, "{{1:a" + Q(1) + "b}}"), false),
    ("short closing brace in raw format", I(2, 3, "{{1:a}b}}"), false),
    ("empty raw format", I(2, 3, "{{1:}}"), true),
    ("raw format newline", I(2, 3, "{{1:a\nb}}"), true),
    ("raw format trailing space", I(2, 3, "{{1:000 }}"), true),
    ("space before interpolation close", I(2, 3, "{{1 /* gap */ }}"), true),
    ("newline within hole", I(2, 3, "{{1+\n2}}"), true),
    ("directive spelling within body", P(3, "\n#if literal\n"), true),
    ("empty multiline raw string", P(3, "\n\n"), true),
    ("one line break only", P(3, "\n"), false),
    ("overlong close after format", I(2, 3, "{{1:000}}}}"), false),
    ("quote after an opening brace excess", I(2, 4, "{{{" + P(3, "x") + "}}}"), true),
    ("closing delimiter prefix of UTF-8 suffix", P(3, "a") + "U8", true),
    ("blank line with shorter indent", P(3, "\n    a\n  \n    "), true),
    ("blank line with mismatched indent", P(3, "\n    a\n\t\n    "), false),
];

var options = CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.CSharp11);
Console.WriteLine($"Roslyn {typeof(CSharpSyntaxTree).Assembly.GetName().Version}");
int mismatches = 0;
foreach (var (name, expr, valid) in cases)
{
    var tree = CSharpSyntaxTree.ParseText("class C { object P => " + expr + "; }", options);
    var root = tree.GetRoot();
    var errors = tree.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToArray();
    bool accepted = errors.Length == 0;
    if (name == "excess brace spans" && accepted)
    {
        var hole = root.DescendantNodes().OfType<InterpolationSyntax>().Single();
        accepted = hole.OpenBraceToken.Text == "{{" && hole.CloseBraceToken.Text == "}}" &&
            hole.Expression.IsKind(SyntaxKind.AddExpression) &&
            root.DescendantNodes().OfType<InterpolatedStringTextSyntax>().Select(item => item.TextToken.Text)
                .SequenceEqual(["left{", "}right"]);
    }
    if (name == "alignment, format and excess brace" && accepted)
    {
        var hole = root.DescendantNodes().OfType<InterpolationSyntax>().Single();
        accepted = hole.AlignmentClause?.Value.ToString() == "8" && hole.FormatClause?.FormatStringToken.Text == "000";
    }
    if (valid != accepted)
        mismatches++;
    Console.WriteLine($"{(valid == accepted ? "OK" : "MISMATCH")} {(accepted ? "accept" : "reject")} {name} [{string.Join(", ", errors.Select(e => e.Id))}]");
    if (accepted)
    {
        foreach (var item in root.DescendantNodes().OfType<InterpolationSyntax>())
            Console.WriteLine($"  Hole {item.OpenBraceToken.Text.Length}/{item.CloseBraceToken.Text.Length} {item.Expression.Kind()} format={item.FormatClause?.FormatStringToken.Text}");
        foreach (var item in root.DescendantNodes().OfType<InterpolatedStringTextSyntax>())
            Console.WriteLine($"  Text {System.Text.Json.JsonSerializer.Serialize(item.TextToken.Text)}");
    }
}
(string Name, string Source)[] directiveCases =
[
    ("directive text inside raw body, active directives after",
        "class C { string P => " + P(3, "\n#if literal\n") + ";\n#if ON\nint X;\n#endif\n}"),
    ("unterminated raw delimiter in disabled region",
        "class C {\n#if OFF\n" + Q(5) + " unterminated\n#endif\nint X;\n}"),
];
foreach (var (name, source) in directiveCases)
{
    var tree = CSharpSyntaxTree.ParseText(source, options.WithPreprocessorSymbols("ON"));
    bool accepted = tree.GetDiagnostics().All(d => d.Severity != DiagnosticSeverity.Error)
        && tree.GetRoot().DescendantNodes().OfType<VariableDeclaratorSyntax>().Any(v => v.Identifier.Text == "X");
    if (!accepted)
        mismatches++;
    Console.WriteLine($"{(accepted ? "OK" : "MISMATCH")} accept {name}");
}

Console.WriteLine($"{cases.Length + directiveCases.Length} fixtures, {mismatches} mismatches");
return mismatches == 0 ? 0 : 1;
