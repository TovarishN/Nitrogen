# Scan tests: a native lookahead predicate

A grammar sometimes has to try an alternative it can only reject late. In C# 10 and later, every expression that starts with an identifier or `(` first tries a lambda, because a lambda may have an explicit return type: `Foo(a, b)` parses as return type `Foo` with parameters `(a, b)`, and only the missing `=>` rejects it. On Roslyn's `src/Compilers`, 21% of all parser work went into these failed lambda attempts. Roslyn's own parser avoids the cost with a token scan for `=>` before it commits to a lambda.

A lookahead written in the grammar, such as `&(Head* "=>")` over balanced groups, does not help: grammar steps cost as much per character as the parse they would avoid, and the scan re-reads each argument list once per nesting level. Measured in Nitride, it made the corpus 13% slower. The scan has to be native code.

## Choice

Let a grammar call a `boundary` finder as a zero-width test. `scan(B)` matches the empty string where the finder `B` reports an end, and fails where it returns `-1`. It consumes nothing and adds no node, kind, field or memo entry.

```ngr
boundary LambdaArrow = CSNitrogen.Syntax.LambdaBoundary.FindArrow;

| LambdaExpression = !context(InRelationalPatternOperand) …
    scan(LambdaArrow) Attributes:LambdaAttributes? …
```

`!scan(B)` matches where the finder finds no end; `&scan(B)` means the same as `scan(B)`.

The finder is the same static method a `bounded` group calls, with the same signature `int Find(ref BoundaryInput input)`, so no new declaration kind is needed. A finder written for one use may serve both.

A separate `scanner` declaration was considered. It would differ only in the meaning of the returned offset, which a scan test ignores beyond the range check.

## Semantics

- `scan(B)` is valid in syntax rules and extension alternatives. In a token or lexical block it is an error, as `context(X)` is in a token; in a grammar function body it is an unknown function.
- `B` resolves in the declaring module alone, like a `bounded` group.
- Both readers parse `scan(B)` as an ordinary grammar-function call. Function expansion turns a call of `scan` with one bare name into a scan test when no grammar function named `scan` is visible from the calling module. Without such a function the call could not expand, so existing grammars keep their meaning, including those that define a `scan` function; the self-hosted `Nitrogen.ngr` grammar is unchanged. Validation then reports an unknown boundary by name.
- Trivia is skipped before the test, as before any element of a syntax sequence, so the finder starts at the next token.
- Everything the finder reads through `BoundaryInput.TryRead` is recorded as read by the enclosing rule, on failure as well as success, along with the reported end. An edit to text the finder read invalidates the rule's incremental reuse. A finder may read past the end of the rule that calls it.
- A returned end must lie between the start and the end of the input; another value throws, as for `bounded`.
- Exceptions from the finder propagate.
- In a quotation or pattern, whose text has holes a finder cannot read, the test succeeds. A grammar whose scan only rejects alternatives that would fail anyway parses quotations as it did before the scan.

For analysis the test is like `context(X)`: nullable, with no first characters and no first or follow lookahead, and no node.

## Correctness obligation

The scan is part of the language, not a hint. A finder that rejects text the rest of the alternative would accept changes the parse. A finder used as a filter must be conservative: it may accept text that the alternative then rejects, never the reverse.

## Tests

`ScanSyntaxTests` and the `ScanTests.ngr` fixture cover:

- a passing scan that consumes nothing and adds no node;
- a failing scan that rejects an alternative after one finder call;
- `!scan` both ways;
- incremental reparses matching fresh parses, including a node whose scan read past its own end, which must not be reused after an edit there (verified to fail when the finder's reads are not recorded);
- finder exceptions;
- quotations;
- both grammar readers producing the same model;
- validation errors for an unknown boundary, a rule used as a boundary, a token, a lexical block and a grammar function;
- an existing grammar function named `scan`, which keeps its meaning.
