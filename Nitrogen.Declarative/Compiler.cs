using System.Reflection;
using Nitrogen;
using Nitrogen.Binding;
using Nitrogen.Semantic;
using Nitrogen.Semantics;
using Nitrogen.Declarative.Syntax;

namespace Nitrogen.Declarative;

// All authored document kinds use this whole-document parse/bind/check/HIR/projection path.
public static class DocumentCompiler
{
    public static T Compile<T>(string source, string path, Language language, Rule start, int rootKind,
        IEnumerable<ProjectionHandler> handlers)
    {
        if (source.Length > 65536) throw new ArgumentException("document exceeds 64 KiB");
        using var parsed = language.Parse(source, start);
        var messages = new List<ProgramDiagnostic>();
        SourceOrigin Origin(TextSpan span) => new(path, Guid.Empty, -1, span);
        foreach (var d in parsed.Diagnostics)
            if (d.Severity == DiagnosticSeverity.Error) messages.Add(new("DSL0001", Origin(d.Span), parsed.FormatMessage(d)));
        if (!parsed.Success || parsed.HasErrors)
            throw new DocumentCompilationException(messages.Count > 0 ? messages : [new("DSL0001", Origin(default), "parsing failed")]);
        var project = new Project(language);
        project.Set(path, parsed.Tree);
        using var semantics = new ProjectSemantics(project);
        var file = semantics[path];
        messages.AddRange(project.Diagnostics(path).Select(d => new ProgramDiagnostic(d.Code, Origin(d.Span), d.Message)));
        messages.AddRange(file.Diagnostics().Select(d => new ProgramDiagnostic(d.Code, Origin(d.Span), d.Message)));
        if (messages.Count != 0) throw new DocumentCompilationException(messages);
        var lowered = HirLowering.LowerSelected(file, new HashSet<int> { rootKind }, Guid.NewGuid(), SemanticCheckScope.SubtreeAndAncestors);
        if (lowered.Diagnostics.Count != 0) throw new DocumentCompilationException(lowered.Diagnostics.Select(d => new ProgramDiagnostic(d.Code,d.Origin,d.Message)).ToArray());
        var registry = new ProjectionRegistry(language.SemanticCatalog, handlers);
        var result = HirProjector.Project(lowered.Roots.Single(), registry);
        if (result.Diagnostics.Count != 0) throw new DocumentCompilationException(result.Diagnostics.Select(d => new ProgramDiagnostic(d.Code,d.Origin,d.Message)).ToArray());
        return (T)result.Value!.Value;
    }
}

// Bootstrap describes the declaration language itself, independent of any consuming domain.
public static class MetaKernel
{
    static readonly Type[] Nodes = typeof(Node).Assembly.GetTypes()
        .Where(t => typeof(Node).IsAssignableFrom(t) && !t.IsAbstract).ToArray();
    static readonly Dictionary<Type, ConstructorInfo> Constructors = Nodes.ToDictionary(t => t, t => t.GetConstructors().Single(c => c.IsPublic));
    static SemanticType TypeOf(Type t)
    {
        if (t == typeof(string)) return SemanticTypes.Text;
        if (t == typeof(float)) return SemanticTypes.Scalar;
        if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(IReadOnlyList<>)) return SemanticTypes.SequenceOf(TypeOf(t.GetGenericArguments()[0]));
        Type category = typeof(Expr).IsAssignableFrom(t) ? typeof(Expr)
            : typeof(TypeExpr).IsAssignableFrom(t) ? typeof(TypeExpr)
            : typeof(Declaration).IsAssignableFrom(t) ? typeof(Declaration)
            : typeof(ActionDecl).IsAssignableFrom(t) ? typeof(ActionDecl) : t;
        return SemanticType.Named("Meta", category.Name);
    }
    static readonly Dictionary<Type, OperationSignature> Operations = Nodes.ToDictionary(t => t,
        t => new OperationSignature("Meta." + t.Name, TypeOf(t), Constructors[t].GetParameters().Select(p => TypeOf(p.ParameterType)).ToArray()));
    // GuardAction also inhabits ActionDecl. Its own semantic result must be the common action category.
    static MetaKernel()
    {
        Operations[typeof(GuardAction)] = new("Meta.GuardAction", SemanticType.Named("Meta", nameof(ActionDecl)), SemanticType.Named("Meta", nameof(Expr)));
        Module = new("Meta", ["Core"], Nodes.Select(TypeOf).Append(SemanticType.Named("Meta", nameof(ActionDecl))).Distinct().ToArray(), Operations.Values);
        Handlers = Nodes.Select(t => new ProjectionHandler(Operations[t], a =>
        {
            var parameters = Constructors[t].GetParameters();
            var value = (Node)Constructors[t].Invoke(parameters.Select((p, i) => ConvertArgument(a[i], p.ParameterType)).ToArray());
            value.Origin = a.SelectMany(x => x.Origins).FirstOrDefault();
            return new(Operations[t].Result, value);
        })).ToArray();
    }
    public static SemanticModule Module { get; }
    public static IReadOnlyList<ProjectionHandler> Handlers { get; }
    static readonly Lazy<Language> CachedLanguage = new(CreateLanguage);
    static unsafe Language CreateLanguage() => new LanguageBuilder().Add(MetaModule.Instance).AddSemantic(Module)
        .WithTrivia(&Whitespace.Skip, Whitespace.Start).Build();
    public static Language Language => CachedLanguage.Value;
    public static ContractDoc Contract(string source, string path) => DocumentCompiler.Compile<ContractDoc>(source, path, Language, MetaModule.ContractDocument, MetaKinds.ContractDocument, Handlers);
    public static ProjectionDoc Projections(string source, string path) => DocumentCompiler.Compile<ProjectionDoc>(source, path, Language, MetaModule.ProjectionDocument, MetaKinds.ProjectionDocument, Handlers);
    public static MachineDoc Machine(string source, string path) => DocumentCompiler.Compile<MachineDoc>(source, path, Language, MetaModule.MachineDocument, MetaKinds.MachineDocument, Handlers);
    static object ConvertArgument(ProjectedValue value, Type target)
    {
        if (target.IsGenericType && target.GetGenericTypeDefinition() == typeof(IReadOnlyList<>))
        {
            var values = (IReadOnlyList<ProjectedValue>)value.Value;
            var array = Array.CreateInstance(target.GetGenericArguments()[0], values.Count);
            for (int i = 0; i < values.Count; i++) array.SetValue(ConvertArgument(values[i], target.GetGenericArguments()[0]), i);
            return array;
        }
        return value.Value;
    }
    public static string Unquote(string text) => text[1..^1];
}
public static class Whitespace
{
    public static AsciiSet Start => AsciiSet.Of(" \t\r\n/");
    public static int Skip(ReadOnlySpan<char> text, int p)
    {
        while (p < text.Length)
        {
            if (char.IsWhiteSpace(text[p])) { p++; continue; }
            if (text[p] == '/' && p + 1 < text.Length && text[p + 1] == '/') { while (p < text.Length && text[p] != '\n') p++; continue; }
            break;
        }
        return p;
    }
}
