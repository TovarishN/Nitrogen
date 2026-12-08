# Declarative Counter

A standalone consumer of `Nitrogen.Declarative`, with no panel or editor dependency in its executable. Its native boundary supplies an immutable Tick record; the authored contract declares types/capabilities, the projection maps Tick, and the machine owns accumulation and rejection.

```sh
dotnet run --project examples/Counter/Counter.csproj
```

Expected output: `Counter: 7`.

`CounterEditor.cs` is excluded from application compilation and exported only as a workspace helper through `nitrogen.json`. Open this folder using the matching Nitrogen development server to get schema and machine diagnostics. The sources and grammar are referenced from the library rather than copied here.
