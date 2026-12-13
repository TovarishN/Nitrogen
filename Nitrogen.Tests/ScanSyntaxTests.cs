using Nitrogen.Grammar;
using Nitrogen.Ngr;
using Nitrogen.Workspace;
using Xunit;
using G = Nitrogen.Tests.ScanTests;

namespace Nitrogen.Tests;

/// <summary>Finds the end of <c>=&gt;</c> after a name, reading only what it needs.</summary>
internal static class ScanFixtureScanner
{
    [ThreadStatic] internal static int Calls;

    public static int FindArrow(ref BoundaryInput input)
    {
        Calls++;
        int at = input.Start;
        while (input.TryRead(at, out char c) && c is >= 'a' and <= 'z') at++;
        while (input.TryRead(at, out char c) && c == ' ') at++;
        if (!input.TryRead(at, out char first)) return -1;
        if (first == '^') throw new InvalidOperationException();
        return first == '=' && input.TryRead(at + 1, out char second) && second == '>' ? at + 2 : -1;
    }
}

public sealed class ScanSyntaxTests
{
    static readonly Language Fixture = new LanguageBuilder().Add(G.ScanTestsModule.Instance).Build();

    [Fact]
    public void A_passing_scan_consumes_nothing_and_adds_no_node()
    {
        using var result = Fixture.Parse("a => b", G.ScanTestsModule.Lambda);
        Assert.True(result.Success && !result.HasErrors);
        var node = G.LambdaNode.Create(result.Tree, result.Tree.Root);
        Assert.Equal("a", node.Parameter.Text.ToString());
        Assert.Equal("b", node.Body.Text.ToString());
        Assert.Equal(3, result.Tree.ChildCount(result.Tree.Root));
    }

    [Fact]
    public void A_failing_scan_rejects_the_alternative_before_it_parses()
    {
        ScanFixtureScanner.Calls = 0;
        using var result = Fixture.Parse("f(x)", G.ScanTestsModule.Item);
        Assert.True(result.Success && !result.HasErrors);
        Assert.Contains(nameof(G.ScanTestsKinds.Call), SyntaxDumper.Dump(result.Tree));
        Assert.Equal(1, ScanFixtureScanner.Calls);
    }

    [Theory]
    [InlineData("a", true)]
    [InlineData("a => b", false)]
    public void A_negated_scan_matches_where_the_finder_finds_no_end(string text, bool success)
    {
        using var result = Fixture.Parse(text, G.ScanTestsModule.Plain);
        Assert.Equal(success, result.Success && !result.HasErrors);
    }

    [Theory]
    [InlineData("f(x)", "f => x")]
    [InlineData("f => x", "f(x)")]
    [InlineData("f => x", "f => y")]
    [InlineData("fg(x)", "f(x)")]
    public void Incremental_output_matches_a_fresh_parse_when_an_edit_changes_what_the_scan_read(string before, string after)
    {
        using var original = Fixture.ParseIncremental(before, G.ScanTestsModule.Item);
        Assert.True(original.Success);
        using var changed = Fixture.Reparse(original, after, [TextChange.Between(before, after)]);
        using var fresh = Fixture.ParseIncremental(after, G.ScanTestsModule.Item);
        Assert.True(fresh.Success);
        TreeAssert.Same(fresh, changed);
    }

    [Fact]
    public void A_node_is_not_reused_when_an_edit_changes_text_its_scan_read_past_its_end()
    {
        const string before = "a b", after = "a => b";
        using var original = Fixture.ParseIncremental(before, G.ScanTestsModule.Line);
        Assert.True(original.Success && !original.HasErrors);
        using var changed = Fixture.Reparse(original, after, [TextChange.Between(before, after)]);
        using var fresh = Fixture.ParseIncremental(after, G.ScanTestsModule.Line);
        Assert.True(fresh.Success && !fresh.HasErrors);
        TreeAssert.Same(fresh, changed);
    }

    [Fact]
    public void Finder_exceptions_propagate()
    {
        Assert.ThrowsAny<InvalidOperationException>(() => Fixture.Parse("a ^", G.ScanTestsModule.Item).Dispose());
    }

    [Fact]
    public void Quotations_and_patterns_do_not_apply_the_scan()
    {
        var holes = new Dictionary<string, QuoteHole>();
        using var quote = Fixture.CompileQuote("ScanTests.Item", "a => b", holes);
        Assert.Empty(quote.Diagnostics);
        using var pattern = Fixture.CompilePattern("ScanTests.Item", "a => b", holes);
        Assert.Empty(pattern.Diagnostics);
    }

    [Fact]
    public void Both_readers_agree_on_scan_tests()
    {
        const string text = """
            syntax module Demo {
                boundary End = Demo.Scanner.Find;
                syntax Start = scan(End) "x" / !scan(End) "y";
            }
            """;
        var first = GrammarParser.Parse(text);
        var second = NgrParser.Parse(text);
        Assert.True(first.Success, string.Join("; ", first.Diagnostics));
        Assert.True(second.Success, string.Join("; ", second.Diagnostics));
        Assert.Equal(first.File, second.File);
        var expanded = GrammarFunctions.Expand(first.File!.Modules);
        Assert.Empty(expanded.Diagnostics);
        string dump = string.Join("\n", expanded.Modules.Select(module => GrammarDumper.Dump(module)));
        Assert.Contains("(scan End)", dump);
        Assert.Contains("(not (scan End))", dump);
    }

    [Fact]
    public void An_existing_scan_function_keeps_its_meaning()
    {
        const string source = """
            syntax module Demo {
                boundary End = Demo.Scanner.Find;
                function scan(r: Grammar.Rule): Grammar.Rule = r;
                syntax Value = "x";
                syntax Start = scan(Value);
            }
            """;
        var compiled = GrammarCompiler.Compile([new("scan.ngr", source, "Demo")]);
        Assert.False(compiled.HasErrors, string.Join("; ", compiled.Diagnostics.Select(d => d.Diagnostic.Message)));
    }

    [Fact]
    public void A_scan_of_a_rule_reports_an_unknown_boundary()
    {
        const string source = """
            syntax module Demo {
                boundary End = Demo.Scanner.Find;
                syntax Value = "x";
                syntax Start = scan(Value);
            }
            """;
        var compiled = GrammarCompiler.Compile([new("scan.ngr", source, "Demo")]);
        Assert.Contains(compiled.Diagnostics, item => item.Diagnostic.Message.Contains("unknown boundary 'Value'", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("syntax Start = scan(Missing) \"x\";", "unknown boundary")]
    [InlineData("token Start = scan(End) \"x\";", "require syntax rules")]
    [InlineData("syntax Start = lexical { match scan(End) \"x\"; };", "not supported inside a lexical block")]
    [InlineData("function g(): Grammar.Rule = scan(End); syntax Start = g();", "unknown function 'scan'")]
    public void Invalid_scan_tests_are_rejected_before_csharp_emission(string rule, string message)
    {
        string source = $$"""
            syntax module Demo {
                boundary End = Demo.Scanner.Find;
                {{rule}}
            }
            """;
        var compiled = GrammarCompiler.Compile([new("scan.ngr", source, "Demo")]);
        Assert.Empty(compiled.Sources);
        Assert.Contains(compiled.Diagnostics, item => item.Path == "scan.ngr" &&
            item.Diagnostic.Message.Contains(message, StringComparison.Ordinal));
    }
}
