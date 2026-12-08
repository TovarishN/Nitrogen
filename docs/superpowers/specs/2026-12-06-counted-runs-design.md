# Counted runs in Nitrogen grammar rules

The approved width model gives each invocation of a raw-literal rule its own widths. Allow a `lexical { … }` block as the entire body of a syntax rule or an extension alternative so the grammar can consume raw source and resume regular syntax at an interpolation.

A parameter on every width-dependent rule would require parameter-aware memoization and incremental reuse. A C#-specific callback would keep the widths local but leave the grammar front end and other backends with an opaque parse operation. A lexical block keeps the rule declarative and confines width-dependent work to the owning invocation.

## Grammar contract

| Expression | Behavior |
| --- | --- |
| `capture(width, 'c', minimum)` | Consume a maximal run starting at the current cursor if it contains at least the positive literal minimum. Bind its width and emit the source leaf. |
| `run('c', exact, width)` | Consume the run if its width equals the binding. |
| `run('c', shorter, width)` | Consume a nonempty run whose width is less than the binding. |
| `run('c', excess, width)` | Require a run longer than the binding and shorter than twice it. Consume the leading excess, leaving the final captured width. |
| `run('c', prefix, width)` | Require a run at least as wide as the binding and shorter than twice it. Consume the leading captured width, leaving any excess. |
| `text(E)` | Match a nonempty lexical expression and emit one leaf over the entire matched range. |
| `spaced(E)` | Apply ambient trivia once before E. The element retains its usual lexical matching behavior and its leaf excludes the trivia. |
| `parse(Rule)` | Call a normal syntax rule under its ordinary trivia, context and memoization conventions. |

All run operations inspect forward from the cursor. In particular, after a C# object initializer consumes its closing brace, the adjacent two braces can close a width-two hole. A backward check would mistakenly include the initializer's brace.

A lexical block contains local declarations followed by a `match` sequence. A `fragment` expands inline and will have the shape of its expression. An `inline syntax` declaration emits a named typed node and inlines its matcher without a memo boundary. Resolve local declaration names within the block. Qualify emitted kinds and generated view names by the owning rule or alternative, using the existing collision diagnostics on generated names. Public typed owner views can expose their inline syntax nodes in typed fields. Inline declarations cannot serve as parser entry points, rule references from other blocks, or extension targets. Both local declaration forms can refer to widths captured by the initial direct elements of `match`. Make captures unique, positive and unconditional. A capture requires at least one source character. Put the plain and interpolated literal in different alternatives so only the interpolated one captures a dollar width. Predicates, alternatives and repetition keep their existing position and child rollback behavior. Forbid local declaration cycles, unresolved width names, `parse` inside `text`, and width transfer across an ordinary rule call.

At block entry the owner applies its normal leading trivia once. Within the block, literal, character class and token matching are exact at the current cursor, including within alternatives and repetition. Syntax references within the block must use `parse`; `spaced` provides the observable trivia boundary before a standalone colon or an unformatted close. Token references use ordinary token matchers at the current cursor.

Recognize new forms in both the bootstrap reader and the self-hosted grammar. Keep names contextual to their positions and test existing rule names and grammar calls. The checked model records character, positive minimum, lexical binding identity and run mode. Validation and first-set analysis must recognize that every successful run matcher advances. Width-dependent predictions can use the starting character and leave length decisions to the matcher. Reuse the existing tracked and untracked match paths. Every inspected character, including a failed match's first following character or EOF, must contribute to the owner's examined range. Use strict matching for lexical blocks in the first implementation. In recovery mode a syntax call inside the block can match normally but cannot perform repairs. A failed block restores position and children and allows the outer owner to participate in ordinary recovery. Test malformed literals followed by valid declarations and edits that repair a hole.

## C# 11 grammar sketch

The examples use the proposed Nitrogen forms and named C# tokens for horizontal whitespace, line breaks and body characters. The latter exclude double quotes, both braces and all C# line terminators. `RawFormatCharacter` excludes double quotes and braces and admits whitespace and line breaks. The opening and closing multiline line breaks are distinct source ranges.

```ngr
| RawInterpolatedString = lexical {
    fragment TextPiece =
        RawBodyCharacter
        / run('"', shorter, quotes)
        / run('{', shorter, braces)
        / run('}', shorter, braces)
        / run('{', excess, braces);
    fragment EndLine = NewLine HorizontalWhitespace* run('"', exact, quotes);

    inline syntax RawHole =
        Open:run('{', exact, braces)
        Expression:parse(RawInterpolationExpression)
        Alignment:parse(InterpolationWidth)?
        Tail:(FormatTail / UnformattedTail);
    inline syntax FormatTail =
        Colon:spaced(":") Format:text(RawFormatCharacter+)?
        Close:run('}', prefix, braces);
    inline syntax UnformattedTail =
        !spaced(":") Close:spaced(run('}', prefix, braces));

    match Dollars:capture(braces, '$', 1) Open:capture(quotes, '"', 3)
        Body:(
              & (HorizontalWhitespace* NewLine)
                Header:(HorizontalWhitespace* NewLine)
                Parts:(RawHole / text((TextPiece / !EndLine NewLine)+))*
                End:EndLine
            / !(HorizontalWhitespace* NewLine)
                Parts:(RawHole / text(TextPiece+))+
                End:run('"', exact, quotes)
        );
}
```

The example shows the lexical block for interpolated strings. The plain alternative omits braces from the excluded body characters, requires one or more single-line content characters, and uses the same multiline boundaries. It matches an optional adjacent `u8` or `U8` outside the closing quote leaf but inside the lexical block. The C# generated hole expression should share the context resets of the current interpolation rule. A raw format tail owns the colon and any authored format range, including an empty format; text after the close returns to the outer body's rules.

Indentation is a C# lexical diagnostic over the completed literal. Compare the closing indent's exact character sequence with each applicable content line and apply the C# blank-line rules. Use the authored source and the outer hole spans so that newlines consumed by a nested expression are not mistaken for raw content boundaries. Check the rules for an interpolation starting a content line. Report the first offending source span and include those diagnostics in the normal and incremental acceptance checks. The C# preprocessor also needs width-aware region tracking before enabling the feature through CSNitrogen's normal entry point.

## Verification to carry into implementation

- Parse the grammar spellings in both readers and compare their checked models. Cover duplicate declarations, declaration cycles, non-dominating captures, unknown widths, token-mode composition and contextual keyword compatibility.
- Generate and exercise tracked and untracked methods. Compare fresh and incremental tree structure, authored spans and diagnostics across width edits, EOF changes, malformed nested literals and rollback.
- Use the [Roslyn fixture executable](../../../prototypes/csharp11-raw-oracle/README.md) as the syntax oracle. The fixture set adds format rules, object-initializer adjacency, indentation and UTF-8 suffix cases to the prior run-width experiment.
- Integrate first with the .NET generator and runtime. Keep the model independent of source offset units, define the support diagnostic for a backend that cannot lower it, and verify native parity separately.
- Advance the CSNitrogen pin and coverage evidence only after the actual versioned parser passes the oracle and its existing regression gates.

The implementation milestone covered by this spec is the Nitrogen grammar/model and .NET lowering. CSNitrogen integration follows as its own change with indentation, preprocessing and admission checks. The earlier lowering prototype validates width scope and runtime reuse. The grammar in this document is the proposed surface syntax. The current Nitrogen front ends do not implement these forms.

[C# raw-string proposal](https://github.com/dotnet/csharplang/blob/main/proposals/csharp-11.0/raw-string-literal.md)
