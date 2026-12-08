using Nitrogen.Grammar;
using Nitrogen.Ngr;
using Nitrogen.Workspace;
using Xunit;

namespace Nitrogen.Tests;

public sealed class BoundedGrammarTests
{
    [Fact]
    public void Readers_match_on_authored_declaration_and_group_spans()
    {
        const string text = """
            /* 𐐀 */ syntax module Demo {
                boundary End = Demo.Scanner.Find;
                syntax Start = lexical { match "#" bounded(End) { Value:parse(Value) Width:parse(Width)? } ":"; };
                syntax Value = "x";
                syntax Width = "," "w";
            }
            """;
        var first = GrammarParser.Parse(text);
        var second = NgrParser.Parse(text);
        Assert.True(first.Success, string.Join("; ", first.Diagnostics));
        Assert.True(second.Success, string.Join("; ", second.Diagnostics));
        Assert.Equal(first.File, second.File);
        Assert.Contains("(bounded End", GrammarDumper.Dump(first.File!));
    }

    [Theory]
    [InlineData("bounded(Missing) { parse(Value) }", "unknown boundary")]
    [InlineData("bounded(End) { parse(Maybe) }", "must consume")]
    [InlineData("bounded(End) { empty() }", "required parse call")]
    [InlineData("bounded(End) { parse(Value)? }", "required parse call")]
    [InlineData("bounded(End) { parse(TokenRule) }", "requires a syntax rule")]
    [InlineData("Value:bounded(End) { parse(Value) }", "direct, unlabelled")]
    [InlineData("bounded(End) { parse(Value) }+", "direct, unlabelled")]
    [InlineData("bounded(End) { Value:parse(Value) } Value:parse(Value)", "used twice")]
    public void Invalid_groups_are_rejected_before_csharp_emission(string body, string message)
    {
        string source = $$"""
            syntax module Demo {
                boundary End = Demo.Scanner.Find;
                syntax Start = lexical { match "#" {{body}} ":"; };
                syntax Value = "x";
                function empty(): Grammar.Rule = ();
                syntax Maybe = "x"?;
                token TokenRule = "x";
            }
            """;
        var compiled = GrammarCompiler.Compile([new("bounded.ngr", source, "Demo")]);
        Assert.Empty(compiled.Sources);
        Assert.Contains(compiled.Diagnostics, item => item.Path == "bounded.ngr" &&
            item.Diagnostic.Message.Contains(message, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("boundary End Demo.Scanner.Find;", "parse")]
    [InlineData("boundary End = Demo.Scanner.Find", "parse")]
    [InlineData("boundary End = Demo.Scanner.Find; boundary End = Demo.Scanner.Find;", "duplicate")]
    public void Malformed_and_conflicting_boundary_declarations_are_rejected(string declaration, string failure)
    {
        string source = $$"""
            syntax module Demo {
                {{declaration}}
                syntax Value = "x";
            }
            """;
        if (failure == "parse")
        {
            Assert.False(GrammarParser.Parse(source).Success);
            Assert.False(NgrParser.Parse(source).Success);
        }
        else
        {
            var compiled = GrammarCompiler.Compile([new("bounded.ngr", source, "Demo")]);
            Assert.True(compiled.HasErrors);
        }
    }

    [Fact]
    public void An_existing_bounded_function_name_and_boundary_rule_still_parse()
    {
        const string source = """
            syntax module Demo {
                function bounded(r: Grammar.Rule): Grammar.Rule = r;
                syntax boundary = "w";
                syntax Start = bounded(boundary);
                syntax Local = lexical { match bounded("x"); };
            }
            """;
        var first = GrammarParser.Parse(source);
        var second = NgrParser.Parse(source);
        Assert.True(first.Success, string.Join("; ", first.Diagnostics));
        Assert.True(second.Success, string.Join("; ", second.Diagnostics));
        Assert.Equal(first.File, second.File);
        Assert.False(GrammarCompiler.Compile([new("bounded.ngr", source, "Demo")]).HasErrors);
    }

    const string WorkspaceGrammar = """
        syntax module Demo {
            boundary End = Demo.Scanner.Find;
            syntax Head = lexical { match "#" bounded(End) { Value:parse(Value) } ":"; };
            syntax Value = "x";
            syntax Other = Value:"ok";
            syntax function Unrelated():Other = <[ ok ]>;
        }
        """;

    const string Scanner = """
        namespace Demo;
        internal static class Scanner {
            internal static int Find(ref Nitrogen.BoundaryInput input) {
                for (int i = input.Start; input.TryRead(i, out char next); i++)
                    if (next == ':') return i;
                return -1;
            }
        }
        """;

    [Fact]
    public void A_helper_enabled_workspace_can_parse_source_and_validate_unrelated_quotations()
    {
        var workspace = new GrammarWorkspace();
        workspace.SetGrammar("bounded.ngr", WorkspaceGrammar);
        workspace.Sources["Scanner.cs"] = Scanner;
        using var snapshot = workspace.Compile();
        Assert.True(snapshot.Succeeded, string.Join("; ", snapshot.Diagnostics));
        using var parsed = snapshot.Language!.Parse("#x:", snapshot.FindRule("Demo.Head")!.Value);
        Assert.True(parsed.Success && !parsed.HasErrors);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void A_boundary_dependent_authored_quotation_reports_its_capability(bool load, bool hasFinder)
    {
        var workspace = new GrammarWorkspace();
        workspace.SetGrammar("bounded.ngr",
            WorkspaceGrammar.Replace("():Other = <[ ok ]>", "():Head = <[ #x: ]>"));
        if (hasFinder) workspace.Sources["Scanner.cs"] = Scanner;
        using var snapshot = load ? workspace.Compile() : null;
        var diagnostics = snapshot?.Diagnostics ?? workspace.ValidateCompilation();
        Assert.Contains(diagnostics, item => item.IsError && item.Code == "NQ0008" && item.Path == "bounded.ngr");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Finder_signature_errors_point_back_to_the_declaration(bool wrongSignature)
    {
        var workspace = new GrammarWorkspace();
        workspace.SetGrammar("bounded.ngr", WorkspaceGrammar);
        if (wrongSignature)
            workspace.Sources["Scanner.cs"] = Scanner.Replace("int Find", "long Find");
        Assert.Contains(workspace.ValidateCompilation(), error => error.IsError &&
            error.Path == "bounded.ngr" && error.Line == 2);
    }
}
