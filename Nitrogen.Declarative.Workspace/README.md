# Nitrogen.Declarative.Workspace

`ProgramDiagnostics` validates related contract, projection and machine documents from `DocumentDiagnosticContext.Inputs`. Open editor text overrides disk text, and dependency changes revalidate consumers. No application constructors or host capabilities execute. An optional consumer callback can validate domain documents using `StructuralProjection`.

Export a static helper property of type `DocumentDiagnosticProvider` in a configured language's helper sources. `GrammarWorkspace` discovers it; `DocumentAnalysisSession` merges its source-located issues; the language service publishes and clears them, including cross-file targets. Provider exceptions become `NGR0407` diagnostics. Providers are trusted C# helpers, with the same trust boundary as existing composition helpers.

`examples/Counter/CounterEditor.cs` and `nitrogen.json` show source-based helper composition. Configured helper sources include the declarative library's sources and grammar plus this adapter's source; the application itself references the compiled library. Grammar paths, generated namespace and source paths must agree. This mechanism needs the matching Nitrogen server build containing the provider API; older installed servers do not gain it from the config alone.

## Verify

From the repository root:

```sh
dotnet test Nitrogen.Declarative.Tests/Nitrogen.Declarative.Tests.csproj
dotnet build Nitrogen.Cli/Nitrogen.Cli.csproj
python3 Nitrogen.Declarative.Tests/tools/verify_lsp.py
```

The LSP check launches the real CLI, opens Counter's machine, changes it without saving, asserts a ranged `DM0010`, and verifies that a fixing edit clears it. Automated protocol evidence does not establish visual behavior in a running IDE.
