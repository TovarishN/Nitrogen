# Nitrogen.Declarative

Reusable contract, projection and state-machine languages, compiled through Nitrogen's parser, semantic checks and typed HIR. This library has no panel or editor dependency. The `examples/Counter` application consumes its assembly without copying runtime implementation.

- `Meta.ngr`: contracts, constructor projections, machines and expressions.
- `MetaKernel` / `DocumentCompiler<T>`: complete compilation with structured source diagnostics.
- `ContractSchema` / `RecordRuntime`: nominal types, allowlisted native constructors and record invariants.
- `CapabilityRegistry`: exact declared signatures and explicitly supplied pure host operations.
- `ProgramArtifact.Export` / `Read`: version-envelope-independent data serialization and bounded schema/machine revalidation, reused by DOM JavaScript and native Ragdoll consumers. Read models retain source path/span; they do not borrow syntax snapshot identities. Host bindings remain target-specific admission.
- `MachineDefinition`: validated states, guards and assignments; staged execution commits only after successful events.
- `DeclarationValidator` / `StructuralProjection`: schema-only checks and structural data projection for editors, without native constructors or domain capabilities.

See `examples/Counter/Program.cs` and its three authored modules for a complete consumer. `Nitrogen.Declarative.Workspace` separately adds snapshot-based editor diagnostics; applications need not reference it for execution.

## Boundaries

Native records must be immutable and capability handlers pure. Staging cannot undo a host delegate's external side effects. The language supports nominal records, opaque values, bounded one-level sequences, scalar/text/bool expressions and pure capability calls. Geometry, native type bindings, async/effectful execution and unit algebra remain host concerns. Projection constructor names/types are verified only during native runtime admission; schema-only editor checks cannot establish native binding validity.

The package includes its grammar and helper sources under `contentFiles/any/any/Nitrogen.Declarative/` for workspace helper composition. They are content, not application compile items. The generated grammar is already compiled into the library assembly. Local packages are development outputs at the repository version; they are not published releases.
