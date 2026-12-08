using Xunit;
using G = Nitrogen.Tests.CountedRuns;

namespace Nitrogen.Tests;

public sealed class CountedRunParsingTests
{
    static readonly Language Language = new LanguageBuilder().Add(G.CountedRunBlocksModule.Instance).Build();

    [Fact]
    public void Nested_widths_keep_their_own_typed_boundaries_and_raw_trivia()
    {
        string nested = "$\"\"\"{1 + 2}\"\"\"";
        string literal = "$$\"\"\"\"\"left /* keep */{{{" + nested + " }}}right{{3+4}}\"\"\"\"\"";
        using var result = Language.Parse(literal, G.CountedRunBlocksModule.Document);
        Assert.True(result.Success && !result.HasErrors);
        var document = G.DocumentNode.Create(result.Tree, result.Tree.Root);
        var raw = G.RawExpr.Create(result.Tree, document.Value.Index);
        Assert.Equal("$$", result.Tree.GetText(raw.Dollars.Index).ToString());
        Assert.Equal("\"\"\"\"\"", result.Tree.GetText(raw.Open.Index).ToString());
        Assert.Equal(literal, result.Tree.GetText(raw.Index).ToString());

        var holes = Nodes(result.Tree, "Raw_Hole").Select(i => G.Raw_HoleNode.Create(result.Tree, i)).ToArray();
        Assert.Equal(3, holes.Length);
        Assert.Contains(holes, hole => result.Tree.GetText(hole.Value.Index).SequenceEqual(nested));
        Assert.Contains(holes, hole => result.Tree.GetText(hole.Value.Index).SequenceEqual("1 + 2"));
        Assert.Contains(holes, hole => result.Tree.GetText(hole.Value.Index).SequenceEqual("3+4"));
        var outer = holes.Single(hole => result.Tree.GetText(hole.Value.Index).SequenceEqual(nested));
        Assert.Equal("{{", result.Tree.GetText(outer.Open.Index).ToString());
        Assert.Equal("}}", result.Tree.GetText(outer.Close.Index).ToString());
        Assert.Equal(2, Nodes(result.Tree, "Add").Count());
        Assert.Contains(Enumerable.Range(0, result.Tree.NodeCount), node =>
            result.Tree.GetText(node).SequenceEqual("left /* keep */{"));
    }

    [Fact]
    public void Failed_lexical_prefix_leaves_no_children_in_the_competing_alternative()
    {
        using var result = Language.Parse("$\"\"\"!", G.CountedRunBlocksModule.Document);
        Assert.True(result.Success && !result.HasErrors);
        Assert.Single(Nodes(result.Tree, "Fallback"));
        Assert.Empty(Nodes(result.Tree, "Raw"));
    }

    [Theory]
    [InlineData("$\"\"\"a\"\"\"!", "$\"\"\"a\"\"\"\"", false)]
    [InlineData("\"\"\"a\"\"\"", "\"\"\"a\"\"\"\"", false)]
    [InlineData("\"\"\"a\"\"\"+\"\"\"same\"\"\"", "\"\"\"b\"\"\"+\"\"\"same\"\"\"", true)]
    public void Tracked_edits_match_fresh_parse(string before, string after, bool expectSuccess)
    {
        bool pair = before.Contains('+');
        Rule start = pair ? G.CountedRunBlocksModule.Pair : G.CountedRunBlocksModule.Plain;
        if (before.EndsWith('!'))
            start = G.CountedRunBlocksModule.Document;
        using var initial = Language.ParseIncremental(before, start);
        using var changed = Language.Reparse(initial, after, [TextChange.Between(before, after)]);
        using var fresh = Language.ParseIncremental(after, start);
        Assert.Equal(expectSuccess, changed.Success && !changed.HasErrors);
        TreeAssert.Same(fresh, changed);
        if (pair)
            Assert.True(changed.Stats.ReusedNodes > 0);
    }

    [Fact]
    public void Lexical_separated_list_preserves_spaces_as_input()
    {
        using var compact = Language.Parse("a,b", G.CountedRunBlocksModule.Letters);
        using var spaced = Language.Parse("a, b", G.CountedRunBlocksModule.Letters);
        Assert.True(compact.Success && !compact.HasErrors);
        Assert.False(spaced.Success && !spaced.HasErrors);
    }


    [Fact]
    public void Malformed_hole_does_not_consume_the_following_declaration_during_recovery()
    {
        const string before = "record $\"\"\"{1+}\"\"\"; next 42";
        const string after = "record $\"\"\"{1+2}\"\"\"; next 42";
        Rule start = G.CountedRunBlocksModule.Record;
        using var malformed = Language.ParseIncremental(before, start);
        Assert.True(malformed.HasErrors);
        Assert.Contains(Nodes(malformed.Tree, "Number"), node => malformed.Tree.GetText(node).SequenceEqual("42"));
        Assert.Empty(Nodes(malformed.Tree, "Raw"));
        using var repaired = Language.Reparse(malformed, after, [TextChange.Between(before, after)]);
        using var direct = Language.ParseIncremental(after, start);
        Assert.True(repaired.Success && !repaired.HasErrors);
        TreeAssert.Same(direct, repaired);
    }

    [Fact]
    public void An_outer_label_on_a_fragment_preserves_the_single_token_slot()
    {
        using var result = Language.Parse("go", G.CountedRunBlocksModule.LabeledFragment);
        Assert.True(result.Success && !result.HasErrors);
        var view = G.LabeledFragmentNode.Create(result.Tree, result.Tree.Root);
        Assert.Equal("go", result.Tree.GetText(view.Outer.Index).ToString());
    }

    [Fact]
    public unsafe void Strict_recovery_calls_do_not_reuse_or_overwrite_repair_memos()
    {
        var arena = new BuildArena { Recovering = true, CallFlagMask = 3 };
        var memo = new MemoTable();
        var state = new ParserState("1", arena, memo, &StandardTrivia.WhitespaceAndComments) { Language = Language };
        var point = G.CountedRunBlocksModule.Instance.Expr;
        int key = point.GlobalId << 10;
        memo.Set(key, 0, -1, -1);
        var start = state.Mark();
        Assert.True(state.ParseStrict(&ParseExpression));
        Assert.True(state.Recovering);
        state.Reset(start);
        Assert.False(state.ParseExtensible(point, 0));
        Assert.Equal(1, memo.Count);

        static bool ParseExpression(ref ParserState state) => state.ParseExtensible(G.CountedRunBlocksModule.Instance.Expr, 0);
    }


    [Fact]
    public void Successful_optional_predicates_and_choice_branches_preserve_following_slots()
    {
        using var result = Language.Parse("ab", G.CountedRunBlocksModule.PredicateSlots);
        Assert.True(result.Success && !result.HasErrors);
        var view = G.PredicateSlotsNode.Create(result.Tree, result.Tree.Root);
        Assert.False(view.Maybe.HasValue);
        Assert.Equal("b", result.Tree.GetText(view.After.Index).ToString());
    }

    [Fact]
    public void Widths_larger_than_a_byte_still_match_maximal_quote_and_brace_runs()
    {
        string quotes = new('"', 257);
        string marker = new('$', 65);
        string opening = new('{', 65);
        string closing = new('}', 65);
        string literal = marker + quotes + opening + "1+2" + closing + quotes;
        using var result = Language.Parse(literal, G.CountedRunBlocksModule.Document);
        Assert.True(result.Success && !result.HasErrors);
        var hole = G.Raw_HoleNode.Create(result.Tree, Assert.Single(Nodes(result.Tree, "Raw_Hole")));
        Assert.Equal(opening, result.Tree.GetText(hole.Open.Index).ToString());
        Assert.Equal(closing, result.Tree.GetText(hole.Close.Index).ToString());
    }

    static IEnumerable<int> Nodes(SyntaxTree tree, string kind) =>
        Enumerable.Range(0, tree.NodeCount).Where(node => Language.GetKindName(tree.Kind(node)) == kind);
}
