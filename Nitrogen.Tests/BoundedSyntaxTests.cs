using Xunit;
using G = Nitrogen.Tests.BoundedGroups;
using CountedFixture = Nitrogen.Tests.CountedRuns;

namespace Nitrogen.Tests;

internal static class BoundedFixtureScanner
{
    public static int Find(ref BoundaryInput input)
    {
        for (int at = input.Start; input.TryRead(at, out char next); at++)
        {
            if (next == '^') throw new InvalidOperationException();
            if (next == ':')
            {
                // A tilde immediately after the colon changes which colon wins.
                if (!input.TryRead(at + 1, out char following) || following != '~') return at;
            }
        }
        return -1;
    }
}

public sealed unsafe class BoundedSyntaxTests
{
    static readonly Language Fixture = new LanguageBuilder().Add(G.BoundedGroupsModule.Instance).Build();
    static readonly Language Counts = new LanguageBuilder().Add(CountedFixture.CountedRunBlocksModule.Instance).Build();

    [Theory]
    [InlineData("#7:", false)]
    [InlineData("#7,8:", true)]
    public void Generated_group_preserves_flat_typed_fields(string text, bool withWidth)
    {
        using var result = Fixture.Parse(text, G.BoundedGroupsModule.Head);
        Assert.True(result.Success && !result.HasErrors);
        var node = G.HeadNode.Create(result.Tree, result.Tree.Root);
        Assert.Equal("7", node.Value.Text.ToString());
        Assert.Equal(withWidth, node.Width.HasValue);
        Assert.Equal(":", node.Close.Text.ToString());
        Assert.Equal(4, result.Tree.ChildCount(result.Tree.Root));
        Assert.Equal(LiteralRole.Operator, Fixture.GetLiteralRole(G.BoundedGroupsKinds.Head, ":"));
    }

    [Theory]
    [InlineData("Head")]
    [InlineData("Forward")]
    [InlineData("Negative")]
    public void Entered_group_stops_quotes_and_patterns_including_speculative_paths(string entry)
    {
        string category = "BoundedGroups." + entry;
        var holes = new Dictionary<string, QuoteHole>();
        using var quote = Fixture.CompileQuote(category, "#7:", holes);
        Assert.Contains(quote.Diagnostics, diagnostic => diagnostic.Code == "NQ0008" && diagnostic.Span.Start == 1);
        using var pattern = Fixture.CompilePattern(category, "#7:", holes);
        Assert.Contains(pattern.Diagnostics, diagnostic => diagnostic.Code == "NQP0012" && diagnostic.Span.Start == 1);
    }

    [Fact]
    public void Probe_beyond_a_bound_is_invalidated_by_an_edit()
    {
        const string before = "#7:!ok 9", after = "#7:~ok 9";
        using var original = Fixture.ParseIncremental(before, G.BoundedGroupsModule.Entry);
        Assert.True(original.Success);
        using var changed = Fixture.Reparse(original, after, [TextChange.Between(before, after)]);
        using var fresh = Fixture.ParseIncremental(after, G.BoundedGroupsModule.Entry);
        Assert.False(changed.Success);
        TreeAssert.Same(fresh, changed);
    }

    [Theory]
    [InlineData("#7:!ok 9", "#7,8:!ok 9", false)]
    [InlineData("#7:!ok 9", "#7:!ok 8", true)]
    [InlineData("#7:!ok 9", "#7~!ok 9", false)]
    public void Incremental_output_matches_a_fresh_parse_across_bound_and_independent_edits(
        string before, string after, bool expectReuse)
    {
        using var original = Fixture.ParseIncremental(before, G.BoundedGroupsModule.Entry);
        Assert.True(original.Success);
        using var changed = Fixture.Reparse(original, after, [TextChange.Between(before, after)]);
        using var fresh = Fixture.ParseIncremental(after, G.BoundedGroupsModule.Entry);
        TreeAssert.Same(fresh, changed);
        if (expectReuse) Assert.True(changed.Stats.ReusedNodes > 0);
    }

    [Fact]
    public void A_successful_group_can_be_abandoned_for_a_fallback()
    {
        using var result = Fixture.ParseIncremental("#7:", G.BoundedGroupsModule.AfterHead);
        Assert.True(result.Success && !result.HasErrors);
        Assert.Contains(nameof(G.BoundedGroupsKinds.Fallback), SyntaxDumper.Dump(result.Tree));
    }

    [Fact]
    public void Different_bounds_at_one_position_and_caller_rollback_do_not_share_memos()
    {
        var state = State("1+2");
        var mark = state.Mark();
        Assert.True(Expr(ref state));
        state.Reset(mark);
        var before = state.Mark();
        Assert.True(state.ParseBounded(&One, &Expr, "short input"));
        Assert.Equal(1, state.Position);
        state.Reset(before);
        Assert.Equal(before, state.Mark());
        Assert.False(state.ParseBounded(&Two, &Expr, "partial operator"));
        Assert.Equal(before, state.Mark());
        Assert.True(Expr(ref state));
        Assert.Equal(3, state.Position);

        var clean = State("1+2");
        var empty = clean.Mark();
        Assert.True(clean.ParseBounded(&One, &Expr, "short input"));
        clean.Reset(empty);
        Assert.Equal(empty, clean.Mark());
        Assert.True(Expr(ref clean));
        Assert.Equal(3, clean.Position);
    }

    [Fact]
    public void Nested_leases_restore_bounds_and_report_reads_without_exporting_inner_records()
    {
        var state = State("1+2+3", tracking: true);
        Assert.True(state.ParseBounded(&Three, &Outer, "outer"));
        Assert.Equal(3, state.Position);
        Assert.Equal(0, state.Arena.RecordCount);
        Assert.Equal(4, state.Reads.End);
        Assert.Equal(512, state.Arena.IdleBoundedSlots);

        static bool Outer(ref ParserState s)
        {
            var before = s.Mark();
            Assert.False(s.ParseBounded(&Two, &Expr, "inner failure"));
            Assert.Equal(before, s.Mark());
            Assert.True(s.ParseBounded(&One, &Expr, "inner"));
            Assert.Equal(1, s.Position);
            Assert.Equal("1+2", s.Input.ToString());
            return s.MatchLiteral("+2");
        }
    }

    [Fact]
    public void A_lease_memoizes_its_own_matches_and_recovery_disables_repairs()
    {
        var state = State("1+2");
        Assert.True(state.ParseBounded(&One, &Twice, "memoized"));
        Assert.Equal(1, state.Arena.MemoHits);

        var recovery = State("1+2");
        recovery.Arena.Recovering = true;
        Assert.True(recovery.ParseBounded(&One, &Strict, "recovery"));
        Assert.True(recovery.Recovering);

        static bool Twice(ref ParserState s)
        {
            var start = s.Mark();
            if (!Expr(ref s)) return false;
            s.Reset(start);
            return Expr(ref s);
        }

        static bool Strict(ref ParserState s)
        {
            Assert.False(s.Recovering);
            return Expr(ref s);
        }
    }

    [Fact]
    public void Finder_and_parser_exceptions_preserve_caller_state()
    {
        var state = State("1+2", tracking: true);
        var before = state.Mark();
        try { state.ParseBounded(&ThrowFromFinder, &Expr, "finder"); Assert.Fail("finder should throw"); }
        catch (InvalidOperationException) { }
        Assert.Equal(before, state.Mark());
        Assert.Equal(3, state.Reads.End);
        try { state.ParseBounded(&One, &ThrowFromParser, "body"); Assert.Fail("body should throw"); }
        catch (InvalidOperationException) { }
        Assert.Equal(before, state.Mark());
        Assert.Equal("1+2", state.Input.ToString());
        Assert.Equal(256, state.Arena.IdleBoundedSlots);

        static int ThrowFromFinder(ref BoundaryInput input)
        {
            var copy = input;
            copy.TryRead(2, out _);
            throw new InvalidOperationException();
        }

        static bool ThrowFromParser(ref ParserState state)
        {
            Expr(ref state);
            throw new InvalidOperationException();
        }
    }

    [Fact]
    public void Throwing_nested_finder_preserves_extensible_call_state_and_outer_lookahead()
    {
        var state = State("#^!!!+", tracking: true, language: Fixture);
        var before = state.Mark();
        state.CallFlags = 3;
        try
        {
            state.ParseBounded(&WithLookahead, &ReadNested, "outer");
            Assert.Fail("nested finder should throw");
        }
        catch (InvalidOperationException) { }
        Assert.Equal(before, state.Mark());
        Assert.Null(state.CallPoint);
        Assert.Equal(3, state.CallFlags);
        Assert.Equal(6, state.Reads.End);
        Assert.Equal("#^!!!+", state.Input.ToString());

        static int WithLookahead(ref BoundaryInput input)
        {
            input.TryRead(5, out _);
            return 4;
        }

        static bool ReadNested(ref ParserState s) =>
            s.ParseExtensible(G.BoundedGroupsModule.Instance.Expr, 0);
    }

    [Fact]
    public void A_body_advanced_past_the_bound_is_rolled_back()
    {
        var state = State("1+2");
        var before = state.Mark();
        Assert.False(state.ParseBounded(&One, &Overshoot, "short input"));
        Assert.Equal(before, state.Mark());

        static bool Overshoot(ref ParserState s)
        {
            s.Position = 2;
            return true;
        }
    }

    [Fact]
    public void Recycled_leases_are_empty_and_idle_capacity_is_capped()
    {
        var arena = new BuildArena();
        var leased = Enumerable.Range(0, 5).Select(_ => arena.RentBoundedMemo()).ToArray();
        leased[0].Set(1, 0, 2, 1);
        foreach (var memo in leased) arena.ReturnBoundedMemo(memo);
        Assert.Equal(1024, arena.IdleBoundedSlots);
        while (arena.IdleBoundedSlots > 0) Assert.Equal(0, arena.RentBoundedMemo().Count);

        var large = arena.RentBoundedMemo();
        for (int i = 0; i < 16_384; i++) large.Set(1, i, 1, i);
        arena.ReturnBoundedMemo(large);
        Assert.Equal(0, arena.IdleBoundedSlots);
    }

    static ParserState State(string text, bool tracking = false, Language? language = null) =>
        new(text, new BuildArena { Tracking = tracking }, new MemoTable(), &StandardTrivia.WhitespaceAndComments)
        { Language = language ?? Counts };

    static bool Expr(ref ParserState state) => state.ParseExtensible(CountedFixture.CountedRunBlocksModule.Instance.Expr, 0);
    static int One(ref BoundaryInput _) => 1;
    static int Two(ref BoundaryInput _) => 2;
    static int Three(ref BoundaryInput _) => 3;
}
