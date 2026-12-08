# Bounded syntax implementation plan

**Goal** — Implement the approved bounded syntax group in the .NET grammar readers, compiler and runtime.

**Spec** — [Bounded syntax calls](../specs/2026-12-07-bounded-syntax-design.md)

1. Add reader and validation fixtures. Model boundary declarations and groups in `GrammarModel.cs`, project them through both readers, and bind and validate direct groups in `LexicalRules.cs` and `GrammarValidator.cs`. Use the same flattened field sequence for validation and typed views.
2. Add runtime tests. Implement tracked `BoundaryInput`, strict slice execution in `ParserState.Bounded.cs`, and private memo leases on the arena. Preserve ordinary memo, reuse and rollback semantics. Return a specific failure from quote and pattern entry points.
3. Add a generated fixture. Emit static finder references with source locations and transparent field matching in `SyntaxCodeWriter.Lexical.cs`. Syntax-only generation emits a capability failure without linking the finder. Verify full builds, workspace analysis, and direct and speculative quotation behavior.
4. Run incremental and rollback regressions, the full Nitrogen suite and a disposable CSNitrogen oracle using the generated surface. Compare fresh and pooled memo runs with matching fingerprints. Leave native lowering and the CSNitrogen production pin for separate changes.

Review cursor bounds, host exceptions, optional slots, lease lifetime, virtual EOF and quotation behavior before publishing.

## Verification

- The full Nitrogen .NET suite passed 2,464 tests. It includes both grammar readers, generated and workspace parsing, and the five review cases for invalid empty groups, scoped rollback, exclusive-end enforcement and authored quotation diagnostics.
- The disposable CSNitrogen checkout used the generated boundary declaration and group against this implementation. All 107 focused Roslyn oracle tests passed for raw strings, UTF-8 suffixes and interpolation newlines. The raw-string tests cover CSharp10–14 profile selection, directive recovery, incremental trees, and typed spans for the expression, alignment and format. The proof used a standalone finder. Sharing its string and comment boundary logic with directive scanning is part of production CSNitrogen adoption.
- The documentation link check passed.

The memo benchmark used Release builds on an Apple M4 Pro with arm64 .NET 10.0.0. Both builds used the same generated grammar and runtime code except for memo table rental, return and trimming. Each process warmed each workload with 80 parses and measured 120 parses. The results are medians of five runs per implementation with execution order alternating between runs. The benchmark measured elapsed time and thread allocation and verified success, diagnostics and node count during every measured parse.

| Workload | Fresh B per parse | Pooled B per parse | Fresh ms per parse | Pooled ms per parse |
| --- | ---: | ---: | ---: | ---: |
| 512 sibling holes | 4,228,098 | 1,026 | 0.527 | 0.443 |
| 32 roots with 12 nested holes each | 3,171,125 | 2,114,357 | 0.372 | 0.353 |
| 512 unbounded controls | 821 | 821 | 0.121 | 0.123 |

The sibling input repeated `#1+2:`. Each nested root wrapped that hole 11 times with a new `#(` opener and `):` closer. The unbounded control repeated `#3:` parsed by an ordinary rule. The full tree dumps matched across all runs. The respective SHA-256 fingerprints were `72caeb21f03dd6af203422f97690ef9e3730be5234168a744226fc3f025adc99`, `2f71cc89a28f174e3f5f4e8d87b81c9f99d0dfb482414ea19ee0183fbbc15873`, and `4952e459caca5f51abd05c633f40e86f6ed423573844192d4f8477525810f666`.
