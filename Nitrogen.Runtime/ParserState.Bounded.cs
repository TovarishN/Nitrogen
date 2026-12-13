namespace Nitrogen;

/// <summary>Tracked, forward-only access to the caller's input for a grammar boundary finder.</summary>
public ref struct BoundaryInput
{
    readonly ReadOnlySpan<char> _input;
    readonly ref int _examined;

    internal BoundaryInput(ReadOnlySpan<char> input, int start, ref int examined)
    {
        _input = input;
        Start = start;
        _examined = ref examined;
    }

    /// <summary>The absolute source offset at which the bounded group begins.</summary>
    public int Start { get; }

    /// <summary>Reads an absolute source position, or observes the end of the enclosing input.</summary>
    public bool TryRead(int position, out char value)
    {
        if (position < Start) throw new ArgumentOutOfRangeException(nameof(position));
        _examined = Math.Max(_examined, Math.Min(position, _input.Length));
        if (position < _input.Length)
        {
            value = _input[position];
            return true;
        }

        value = default;
        return false;
    }
}

internal sealed class BoundedQuotationException(int position) : Exception
{
    internal int Position { get; } = position;
}

public unsafe ref partial struct ParserState
{
    /// <summary>Parses an ordinary syntax sequence up to the absolute offset reported by a boundary finder.</summary>
    public bool ParseBounded(delegate*<ref BoundaryInput, int> findEnd, delegate*<ref ParserState, bool> parse, string name)
    {
        if (InTemplate) return RejectBoundedQuotation();

        int examined = -1;
        var scanner = new BoundaryInput(_text, Position, ref examined);
        int end;
        try
        {
            end = findEnd(ref scanner);
        }
        finally
        {
            if (examined >= 0) MarkRead(examined);
        }

        if (end == -1 || end == Position)
        {
            if (end == Position) MarkRead(end);
            Expect(name);
            return false;
        }
        if (end < Position || end > _text.Length)
            throw new ArgumentOutOfRangeException(nameof(end), end, "The boundary must be in the enclosing input.");
        MarkRead(end);

        var start = Mark();
        var input = _text;
        var memo = Memo;
        var reuse = Reuse;
        bool enclosingBound = InBoundedSyntax;
        var privateMemo = Arena.RentBoundedMemo();
        bool success = false;
        _text = _text[..end];
        Memo = privateMemo;
        Reuse = null;
        InBoundedSyntax = true;
        try
        {
            if (!ParseStrict(parse)) return false;
            SkipTrivia();
            success = Position == end;
            if (!success) Expect("end of bounded input");
            return success;
        }
        finally
        {
            _text = input;
            Memo = memo;
            Reuse = reuse;
            InBoundedSyntax = enclosingBound;
            Arena.MemoWrites = start.MemoWrites;
            if (!success) Reset(start);
            Arena.ReturnBoundedMemo(privateMemo);
        }
    }

    /// <summary>
    /// <c>scan(B)</c>: whether the boundary finder reports an end at the current position. It
    /// consumes nothing, and everything the finder read is recorded for incremental reuse, on
    /// failure as well as success. In a quotation, whose text has holes, the test is not applied.
    /// </summary>
    public bool Scan(delegate*<ref BoundaryInput, int> find)
    {
        if (InTemplate) return true;
        int examined = -1;
        var scanner = new BoundaryInput(_text, Position, ref examined);
        int end;
        try
        {
            end = find(ref scanner);
        }
        finally
        {
            if (examined >= 0) MarkRead(examined);
        }
        if (end == -1) return false;
        if (end < Position || end > _text.Length)
            throw new ArgumentOutOfRangeException(nameof(end), end, "The boundary must be in the enclosing input.");
        MarkRead(end);
        return true;
    }

    /// <summary>Stops a quotation when it reaches syntax that requires a configured boundary finder.</summary>
    public bool RejectBoundedQuotation() => throw new BoundedQuotationException(Position);
}
