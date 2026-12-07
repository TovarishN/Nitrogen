# Bounded syntax calls in lexical blocks

C# raw interpolation recognizes a top-level colon as the start of its format before parsing the expression and optional alignment. For example, `$"""{global::System.String.Empty}"""` has `global` as its expression and `:System.String.Empty` as its format text. Parentheses keep the alias qualifier inside the expression. A counted raw-hole rule needs a way to invoke ordinary typed syntax with a source limit. [C# raw-string proposal](https://github.com/dotnet/csharplang/blob/main/proposals/csharp-11.0/raw-string-literal.md)

## Choice

Use a bounded syntax group with a statically bound, module-local boundary finder. A disposable implementation tested the shared input slice and private memo behavior against the real C# grammar. This design adds a grammar spelling and a tracked input interface for the finder. It preserves the authored source and the generated type and fields of the raw hole.

A grammar context flag could suppress C# constructs that consume colons at interpolation depth zero. Every bracket-owning syntax path would need to reset it, including extensions added later. Giving an exclusive end offset its own entry in every global memo key would permit sharing across bounded calls, at the cost of changing the ordinary memo, recovery seed and incremental record identities. A cleared table rented for one bounded call avoids changing those identities.

## Grammar and binding

```ngr
// Module-level declaration
boundary InterpolationCodeEnd = CSNitrogen.Syntax.RawInterpolationBoundary.FindEnd;

// Within the lexical block that owns the raw literal
inline syntax Hole =
    Open:run('{', exact, braces)
    bounded(InterpolationCodeEnd) {
        Expression:parse(InterpolationExpression)
        Alignment:parse(CSharp.InterpolatedStrings.InterpolationWidth)?
    }
    Tail:(FormatTail / UnformattedTail);
```

A `boundary` declaration names a static C# method in the same compilation or a referenced assembly. The right-hand side is a fully qualified method name, and the emitter qualifies it from the global namespace. The name to the left is scoped to the declaring syntax module. Resolve it by name in that module alone. The declaration is not a token, syntax rule, grammar function or extension point.

A `bounded(Name) { … }` group is an unlabelled direct element of a lexical `match` sequence or an `inline syntax` declaration body. It contains one or more ordinary `parse(Rule)` elements. Labels and optionality on individual calls have the usual meaning. Its first call is required and must be nonnullable. The group contributes its children directly to the owning node in source order. The optional alignment still contributes its usual absent slot. The group has no separate node, kind, property or memo entry.

The initial grammar surface permits ordinary syntax calls inside the group. Starting a new bounded group through a typed child rule is valid. Inline captures, run comparisons, nested bounded groups, group labels and postfix repetition of the group are outside this first spelling. Both grammar readers must agree on models and source spans. The compiler must check name collisions, missing declarations, wrong target kinds, placement, progress and labels before emission. Old uses of `boundary` and `bounded` remain valid where the new contextual forms are not present. The declaration keyword is contextual at a module member. A call to an existing grammar function named `bounded` keeps its existing meaning unless the call is followed by the new braced group. Missing or incompatible static methods produce a C# diagnostic mapped to the authored boundary declaration. The scanner helper is supplied through existing C# project sources and workspace `sources`; generated composition factories need no registry or extra configuration step.

## Boundary finder

The proposed .NET method signature is `static int FindEnd(ref Nitrogen.BoundaryInput input)`. The emitter binds it as a static function pointer. The restricted view is a ref struct that exposes the absolute start offset and `TryRead(int position, out char value)`. A read may start at the start offset and move forward. Any position at or beyond the enclosing input limit reports EOF and tracks that limit. Reads below the start and results outside the enclosing bounds other than `-1` throw `ArgumentOutOfRangeException`. A finder exception propagates, with the caller's state intact and examined reads still reported. The finder returns an absolute exclusive end offset or `-1` for no match. The engine considers an offset valid only when it falls within the enclosing bounds and satisfies the group's progress requirement. It records inspection of the returned boundary even if the finder established it without reading the final character.

The finder is deterministic from the input it reads. Do not have it consult mutable configuration or process state. The restricted input exposes neither the parser nor the full untracked span. Its reads contribute to the enclosing rule's examined extent on success and failure. For a delimiter at the end of the document it records EOF. A scanner of an inner literal can inspect only the input visible to its caller.

The C# finder starts after the opening brace token and stops at the first depth-zero colon or closing brace. Treat comments, ordinary, verbatim and raw strings, character literals and nested interpolations as spans of code that can contain punctuation. Keep expression and alignment in one group and leave format text and the counted closing brace to the lexical owner. Derive the finder and the directive boundary scanner from the same C# string and comment boundary logic, so a syntax policy can recognize the same authored constructs as preprocessing. Keep indentation and the exact curly-brace run checks in their current owners.

## Runtime and pooling

Run the group's generated body strictly against `input[..end]`. Preserve the source origin and every absolute coordinate. Apply each ordinary syntax call's normal leading trivia and skip trailing trivia at the end of the group. Require the cursor to reach the exclusive end. The caller resumes at this cursor on success and handles the delimiter with its restored input. A missing boundary uses the ordinary expectation at the group's start. A result outside the enclosing bounds is a helper contract error. A result at the start has no room for the first required call and fails recognition. A body that leaves unconsumed text reports the expected end of the bounded input at the first unconsumed source position. Keep the existing furthest-failure policy for speculative attempts. Neither the virtual EOF nor the group can create an authored token.

The parser saves its input bound, memo and reuse state before entering the group. Restore them in a finally block. Restore position, frames and children on failure or exception. Preserve examined reads and restore the caller's arena memo-write counter on every exit. Restore it before rolling back a failed call. Keep completed children on success. A later caller rollback can reclaim those children once there are no live memo entries referring to them. A suspended parent parse's memo and tree state stay separate from the bounded invocation.

Rent a cleared memo table on entry and return it only after the parent state has been restored. Separate leases are required for simultaneously active calls even if their offsets coincide. Keep the pool on the parse context with its arena, including test and direct runtime entry points. Retain at most four idle tables and at most 16,384 total idle slots per context. Count pooled slots toward the context's existing retained memo limit. Discard oversized returns and evict idle tables before allowing them to make an otherwise retainable context oversized. Release a lease on failure or exception. Scope-local packrat lookups can use the existing key because the slice is fixed for that lease. The ordinary pass's recovery memo seed never receives entries from the bounded calls.

While the call is bounded, keep tracking enabled and suppress ordinary cross-reparse lookup and record creation for inner rules. Let the enclosing owner publish the normal incremental entry and its full examined extent. An edit that moves a delimiter, affects scanner lookahead, or inserts text at observed EOF invalidates that owner. Normal reuse continues for independent owners. Match strictly inside the group even during outer recovery, using Nitrogen's existing strict-recovery behavior. A failed group lets the enclosing rule participate in normal recovery.

## Tools and portability

The regular .NET generator and helper-enabled workspace use the static finder for source parses. In the first release, entering a bounded group during quote or pattern parsing stops that quotation with a capability diagnostic. This applies in both the syntax-only quotation validator and a loaded language, including when a predicate or an earlier speculative alternative reaches the group. Returning a failed match could make a negative predicate pass or change which alternative wins. Neither quotation path invokes the finder, and the syntax-only compiler emits without referencing C# helper source. Quotations whose parses never enter a bounded group still validate normally in the same grammar set.

The capability error is fatal for a grammar's authored quotation in both `GrammarWorkspace.Compile()` and `ValidateCompilation()`. In source mode, a grammar with bounded calls and unrelated successful quotations compiles normally. Report the capability at the authored quotation's affected offset. The initial implementation leaves execution of boundary-dependent quotations and fallback selection for a future design. First-set, token presentation and static syntax analysis treat the body as a normal sequence of calls and accept the new forms.

The checked model records the module-local boundary identity and the participating fields. Nullability and left-recursion analysis descend through the group, and its first set comes from its required first call. A backend uses its normal absolute source coordinate system and must implement equivalent tracking and memo isolation before accepting the construct. A backend without support reports the declaration or use as unsupported. Native lowering and any changes to the CSNitrogen dependency pin are separate milestones.

## Acceptance

- Both grammar readers produce matching models and spans. Cover malformed declarations, unresolved names, wrong call kinds, nullable first calls, duplicate labels, misplaced groups and old identifiers.
- A generated fixture preserves existing typed field names, order and optional slots. Build the fixture as a normal project and in a helper-enabled workspace. Test missing and mismatched helper signatures, unrelated quotations in a mixed grammar, and a reached bounded group in a direct match, an earlier speculative branch, and a negative predicate. Check authored and public quotation diagnostics with and without the helper sources.
- Test same-position unbounded, shorter bounded and longer bounded calls, memo hits within one lease, nested success, nested failure and exception rollback. Test a successful bounded parse followed by outer failure and a fallback. Check table allocation and reset under repeated holes and nested scopes, including oversized tables and return during recovery.
- Compare fresh and incremental trees and diagnostics when a boundary moves, a scan fails, a lookahead edit lands just beyond the consumed expression, or an enclosing owner is reused. Keep ordinary grammar snapshots and recovery behavior covered.
- Run the full Nitrogen .NET suite and the C# 11 oracle against the generated grammar. Compare typed expression, alignment, format presence and text, and authored UTF-16 spans. Cover alias qualifiers, conditional expressions, comments, nested raw strings, and malformed interpolation followed by a real directive. Confirm C# 11–14 profile membership and older profile behavior before preparing a CSNitrogen pin candidate.
- Measure allocations and elapsed time on the same machine and .NET configuration for the fresh-table and pooled-table implementations. Include repeated holes, nested holes and a source without bounded groups. Corroborate every comparison with matching parse output and report the workload and runtime used.
