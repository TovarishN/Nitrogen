# 299 — Declarative runtime library and editor diagnostics

Status: done — merged to main and pushed 2026-12-08 (Gravity issue 299)
Branch: codex/298-declarative-library (named before renumbering from 298 to 299)

Extract Gravity panel experiment's generic contract/projection/machine infrastructure into Nitrogen.Declarative. Add snapshot-based workspace diagnostics for these authored languages and their consumers without executing application capabilities. Use a separate Counter and Gravity panel consumer. Preserve the primary checkout; no release/publication in scope.

Implementation plan: Gravity `docs/superpowers/plans/2026-10-23-declarative-library-editor.md`.

## Result

- Added runtime and separate snapshot-editor adapter projects, independent Counter, local package outputs, and 13 regression tests.
- Added generic helper-exported DocumentDiagnosticProvider support, input overlays, language-service routing and cross-file diagnostic clearing.
- Counter prints 7. Real CLI/LSP unsaved edit produces ranged DM0010; fixing it clears the diagnostic. No global server/extension installation changed.
- Existing suite: 2,207 passed on final complete run; new suite: 13 passed. First complete run had one MemoTable cached-context NRE; isolated and complete reruns passed without parser changes.
- Gravity consumer: 67 checks pass (19 panel/tooling, 40 runtime, 2 authored contract, 6 editor).
- Fresh review: cross-file clearing finding reproduced red, fixed, verified green and reviewer confirmed resolved. No remaining findings.
- Main Nitrogen checkout untouched. Both branches remain local and unmerged; packages are not published. Native constructor-binding validity still requires host admission; editor checks are schema/structural only.

## Portable program follow-up

Added ProgramArtifact.Export/Read after a demonstrated second native target consumer. Bounded JSON reading rebuilds and revalidates complete contract/machine models, exact Core signatures and source origins, without loading executable code or host bindings. Null text entries reject as admission diagnostics. Panel envelopes and geometry remain consumer-owned. Roundtrip/rejection tests bring the library suite to15passing. Gravity native opt-in uses existing native geometry; JavaScript target149tests and135fresh C# scenarios still pass. Changes remain isolated, local/unmerged and unpublished.
