namespace Nitrogen;

internal sealed partial class BuildArena
{
    const int MaxIdleBoundedMemos = 4;
    const int MaxIdleBoundedSlots = 16_384;
    MemoTable?[]? _boundedMemos;
    int _boundedMemoCount;

    internal int IdleBoundedSlots { get; private set; }

    internal MemoTable RentBoundedMemo()
    {
        if (_boundedMemoCount == 0) return new MemoTable();
        int slot = --_boundedMemoCount;
        var memo = _boundedMemos![slot]!;
        _boundedMemos[slot] = null;
        IdleBoundedSlots -= memo.Capacity;
        return memo;
    }

    internal void ReturnBoundedMemo(MemoTable memo)
    {
        if (_boundedMemoCount == MaxIdleBoundedMemos || memo.Capacity > MaxIdleBoundedSlots - IdleBoundedSlots)
            return;

        memo.Clear();
        _boundedMemos ??= new MemoTable?[MaxIdleBoundedMemos];
        _boundedMemos[_boundedMemoCount++] = memo;
        IdleBoundedSlots += memo.Capacity;
    }

    internal void TrimBoundedMemos(long slotBudget)
    {
        while (_boundedMemoCount > 0 && IdleBoundedSlots > slotBudget)
            RentBoundedMemo();
    }
}
