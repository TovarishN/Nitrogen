using Nitrogen.Semantic;
namespace Nitrogen.Declarative;

public abstract record Node { public SourceOrigin Origin { get; set; } }
public abstract record Declaration : Node;
public sealed record ContractDoc(string Name, IReadOnlyList<Declaration> Items) : Node;
public sealed record OpaqueDecl(string Name) : Declaration;
public sealed record RecordDecl(string Name, IReadOnlyList<FieldDecl> Fields, IReadOnlyList<InvariantDecl> Checks) : Declaration;
public sealed record CapabilityDecl(string Name, IReadOnlyList<TypeExpr> Inputs, TypeExpr Result) : Declaration;
public sealed record FieldDecl(string Name, TypeExpr Type) : Node;
public sealed record InvariantDecl(string Code, string Message, Expr Condition) : Node;
public abstract record TypeExpr : Node;
public sealed record NamedType(string Name) : TypeExpr;
public sealed record SequenceType(TypeExpr Element) : TypeExpr;
public sealed record ProjectionDoc(IReadOnlyList<ProjectionDecl> Items) : Node;
public sealed record ProjectionDecl(string Record, string Target) : Node;
public sealed record MachineDoc(string Name, TypeExpr Event, IReadOnlyList<Requirement> Requires,
    IReadOnlyList<FieldDecl> Variables, IReadOnlyList<ActionDecl> Guards, StateRef Initial,
    IReadOnlyList<StateDecl> States, IReadOnlyList<TransitionDecl> Transitions) : Node;
public sealed record Requirement(string Name) : Node;
public sealed record StateRef(string Name) : Node;
public sealed record StateDecl(string Name) : Node;
public sealed record TransitionDecl(string Event, StateRef From, StateRef To, IReadOnlyList<ActionDecl> Actions) : Node;
public abstract record ActionDecl : Node;
public sealed record GuardAction(Expr Condition) : ActionDecl;
public sealed record SetAction(string Name, Expr Value) : ActionDecl;
public abstract record Expr : Node;
public sealed record ReferenceExpr(string Path) : Expr;
public sealed record CallExpr(string Operation, IReadOnlyList<Expr> Arguments) : Expr;
public sealed record NumberExpr(float Value) : Expr;
public sealed record TextExpr(string Value) : Expr;
public sealed record BooleanExpr(string Value) : Expr;

public sealed class DeclarationException(string code, SourceOrigin origin, string message)
    : ArgumentException($"{origin.Path}:{origin.Span.Start}+{origin.Span.Length}: {code}: {message}")
{
    public string Code { get; } = code;
    public SourceOrigin Origin { get; } = origin;
}
public static class Reject
{
    public static void Unless(bool condition, string code, Node at, string message)
    {
        if (!condition) throw new DeclarationException(code, at.Origin, message);
    }
}

public sealed record ProgramDiagnostic(string Code, SourceOrigin Origin, string Message);
public sealed class DocumentCompilationException(IReadOnlyList<ProgramDiagnostic> diagnostics)
    : ArgumentException(string.Join("\n", diagnostics.Select(d => $"{d.Origin.Path}:{d.Origin.Span}: {d.Code} {d.Message}")))
{
    public IReadOnlyList<ProgramDiagnostic> Diagnostics { get; } = diagnostics;
}
