# Counted runs implementation plan

> **For agentic workers:** Use executing-plans to follow the checked stages below.

**Goal** — Parse, validate and generate owner-local lexical blocks in the Nitrogen .NET compiler.

**Architecture** — Both readers project the same source-spanned lexical nodes. Validation resolves local declarations and determines capture visibility before generation. Generated helpers retain widths as method-local values passed to width-dependent helpers, with normal rule calls at syntax boundaries.

**Spec** — [Counted runs in Nitrogen grammar rules](../specs/2026-12-06-counted-runs-design.md)

## Constraints

Keep capture values out of parser context and memo identities. Preserve the existing grammar for ordinary token and syntax declarations and restrict lexical blocks to whole owners. Use tracked character reads and ordinary syntax calls. CSNitrogen integration follows separately.

## Review focus

- An ordinary grammar function with a name shared by a new operation must remain callable outside a lexical block.
- A capture visible to a local declaration at one call site may be unavailable at an earlier call site.
- Local typed nodes with equal names under different owners must have stable, distinct kinds.
- A change just after a maximal run or at EOF can invalidate an otherwise unchanged consumed span.
- Ordinary trivia must resume inside a hole while body text keeps spaces and comment-like source verbatim.

## Task 1 — Shared grammar model and readers

- [x] Add source-spanned lexical block, declaration, run and wrapper records in `GrammarModel.cs`. Use `NameDecl` for bound widths and local declarations.
- [x] Add bootstrap and self-hosted reader parity tests in `Nitrogen.Tests/Grammar/CountedRunGrammarTests.cs`. Check the block bounds, local declaration kind, escaped character, capture minimum, all run modes and wrapper operands, including an astral comment before the declaration.
- [x] Verify the parity fixtures fail before implementing the readers.
- [x] Add contextual productions in `GrammarParser.cs` and `Nitrogen.ngr`, with HIR signatures in `GrammarSemantics.cs` and projection in `NgrProjector.cs`. Treat ordinary call names outside the block as existing grammar functions. Add dump support in `GrammarDumper.cs`.
- [x] Run `dotnet test Nitrogen.Tests --filter 'FullyQualifiedName~CountedRunGrammarTests|FullyQualifiedName~SelfHostingTests'`.

## Task 2 — Lexical binding and generated shape

- [x] Add compiler tests in `CountedRunGrammarTests.cs` for missing, repeated and non-dominating captures, nullable repetition, declaration cycles, implicit syntax calls, and equal local node names across owners.
- [x] Add lexical validation to `GrammarValidator.cs` and a dedicated lexical block model. Expose children to expression traversal in `GrammarExtraction.Transform.cs` and preserve scoped names during expansion in `GrammarFunctions.cs`.
- [x] Resolve a local declaration before normal rule lookup. Check capture dominance at each reachable reference. Expand fragments for shape; retain owner-qualified inline syntax kinds in `EmitModel.cs` and emitted views in `ViewWriter.cs`.
- [x] Run the grammar validator, compiler, and generated view tests.

## Task 3 — .NET lowering and incremental checks

- [x] Add a generated fixture with width-three and width-five quotes and nested width-one and width-two holes. Assert normal and incremental tree equality, raw versus spaced trivia behavior, authored text and typed children, rollback, and edit invalidation after a run and at EOF.
- [x] Produce the lexical paths in `SyntaxCodeWriter.cs`, using local captures in the owner method, inline declaration helpers without memo entries, and ordinary calls for `parse`. Make code generation respect minimum progress and token tracking and make a failed lexical block atomic to outer recovery.
- [x] Include lexical block start terminals in prefix dispatch and disable recovery-site synthesis inside the block. Report unsupported expressions inside lexical owners during validation.
- [x] Run the retained regression suite, generated fixtures and both disposable prototypes. Use `dotnet test Nitrogen.Tests` for the integrated .NET check.

## Verification

The full Nitrogen .NET suite passed 2,426 tests. The Roslyn fixture executable matched all 36 expectations. The earlier lowering prototype passed 103 checks. A disposable project compiled the design's grammar sketch using the new compiler and passed nine format and multiline cases with a small expression grammar.

The reviewer found two issues that needed regression tests. Nullable syntax references are checked against the prepared model before code generation, and lexical list loops also check cursor progress. Strict lexical parsing bypasses extensible-rule memo entries only when nested in a recovery pass, preserving the regular tracked memo keys. The C# grammar and Nitride backend are separate integration changes.
