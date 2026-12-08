using Nitrogen.Grammar;
using Nitrogen.Ngr;
using Xunit;

namespace Nitrogen.Tests;

public sealed class CountedRunGrammarTests
{
    [Theory]
    [InlineData("""
        syntax module Example {
            syntax Root = lexical {
                fragment Quotes = run('"', shorter, q);
                inline syntax Hole = run('{', exact, b) parse(Inner) spaced(run('}', prefix, b));
                match Marker:capture(b, '$', 1) Open:capture(q, '"', 3)
                    Items:(Hole / text((Quotes / run('{', excess, b) / ['\u0061'])+))*
                    Close:run('"', exact, q);
            };
            syntax Inner = "expr";
        }
        """)]
    [InlineData("""
        /* 𐐀 */ syntax module Example {
            extensible syntax Expr {
                | Raw = lexical { match capture(width, '\u0022', 17) [^ '"']+ run('"', exact, width); }
            }
        }
        """)]
    public void Readers_agree_on_counted_run_models(string source)
    {
        var bootstrap = GrammarParser.Parse(source);
        var selfHosted = NgrParser.Parse(source);
        Assert.True(bootstrap.Success, string.Join("; ", bootstrap.Diagnostics));
        Assert.True(selfHosted.Success, string.Join("; ", selfHosted.Diagnostics));
        Assert.Equal(GrammarDumper.Dump(bootstrap.File!), GrammarDumper.Dump(selfHosted.File!));
        Assert.Equal(bootstrap.File, selfHosted.File);
    }

    [Theory]
    [InlineData("lexical { match capture(q, 'a', 0); }", "capture minimum")]
    [InlineData("lexical { match capture(q, 'a', 1) capture(q, 'b', 1); }", "duplicate captured width")]
    [InlineData("lexical { match run('a', exact, q) capture(q, 'a', 1); }", "unknown captured width")]
    [InlineData("lexical { fragment A = B; fragment B = A; match A; }", "cyclic lexical declaration")]
    [InlineData("""lexical { match (&"a")*; }""", "repeated lexical expression")]
    [InlineData("lexical { match text(parse(Inner)); }", "text cannot call a syntax rule")]
    [InlineData("lexical { match Inner; }", "requires parse")]
    [InlineData("\"a\" lexical { match \"b\"; }", "whole body")]
    public void Invalid_lexical_rules_report_authored_diagnostics(string expression, string message)
    {
        string source = $"syntax module Example {{ syntax Root = {expression}; syntax Inner = \"a\"; }}";
        var compiled = GrammarCompiler.Compile([new("example.ngr", source, "Example")]);
        Assert.Empty(compiled.Sources);
        Assert.Contains(compiled.Diagnostics, d => d.Diagnostic.Span.Length > 0 && d.Diagnostic.Message.Contains(message, StringComparison.Ordinal));
    }

    [Fact]
    public void Indirect_nullable_lexical_rules_cannot_be_repeated()
    {
        const string source = """
            syntax module Example {
                syntax A = lexical { fragment N = "x"?; match N; };
                syntax B = lexical { match parse(A)*; };
            }
            """;
        var compiled = GrammarCompiler.Compile([new("example.ngr", source, "Example")]);
        Assert.Empty(compiled.Sources);
        Assert.Contains(compiled.Diagnostics, d => d.Diagnostic.Message.Contains("a repeated lexical expression must consume input"));
    }

    [Fact]
    public void Former_rule_and_function_names_remain_usable_outside_lexical_blocks()
    {
        const string source = """
            syntax module Example {
                function run(c: Grammar.Rule): Grammar.Rule = c;
                syntax lexical = "x";
                syntax Root = lexical { }
                syntax Call = run("x");
            }
            """;
        var bootstrap = GrammarParser.Parse(source);
        var selfHosted = NgrParser.Parse(source);
        Assert.True(bootstrap.Success, string.Join("; ", bootstrap.Diagnostics));
        Assert.True(selfHosted.Success, string.Join("; ", selfHosted.Diagnostics));
        Assert.Equal(bootstrap.File, selfHosted.File);
    }

    [Theory]
    [InlineData("run('a', wrong, q)")]
    [InlineData("capture(q, 'a', absent)")]
    [InlineData("parse('a')")]
    public void Readers_do_not_fall_back_to_function_calls_for_malformed_lexical_operations(string expression)
    {
        string source = $"syntax module Example {{ syntax Root = lexical {{ match {expression}; }}; }}";
        Assert.False(GrammarParser.Parse(source).Success);
        Assert.False(NgrParser.Parse(source).Success);
    }

    [Fact]
    public void Unused_inline_typed_declarations_still_report_duplicate_fields()
    {
        const string source = """
            syntax module Example {
                syntax Root = lexical {
                    inline syntax Unused = Field:"a" Field:"b";
                    match "x";
                };
            }
            """;
        var compiled = GrammarCompiler.Compile([new("example.ngr", source, "Example")]);
        Assert.Empty(compiled.Sources);
        Assert.Contains(compiled.Diagnostics, d => d.Diagnostic.Code == GrammarCodes.DuplicateLabel);
    }
}
