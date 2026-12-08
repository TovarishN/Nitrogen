using System.Reflection;
using Nitrogen.Semantic;
namespace Nitrogen.Declarative;

public static class StandardCapabilities
{
    public static IReadOnlyList<OperationSignature> Signatures { get; } =
    [
        new("Core.Greater", SemanticTypes.Bool, SemanticTypes.Scalar, SemanticTypes.Scalar),
        new("Core.AtLeast", SemanticTypes.Bool, SemanticTypes.Scalar, SemanticTypes.Scalar),
        new("Core.And", SemanticTypes.Bool, SemanticTypes.Bool, SemanticTypes.Bool),
        new("Core.TextEqual", SemanticTypes.Bool, SemanticTypes.Text, SemanticTypes.Text),
        new("Core.Add", SemanticTypes.Scalar, SemanticTypes.Scalar, SemanticTypes.Scalar)
    ];
    public static IReadOnlySet<string> Names { get; } = Signatures.Select(x => x.Id).ToHashSet(StringComparer.Ordinal);
    internal static IReadOnlyDictionary<string, Delegate> Handlers { get; } = new Dictionary<string, Delegate>
    {
        ["Core.Greater"] = (Func<float,float,bool>)((a,b) => a > b),
        ["Core.AtLeast"] = (Func<float,float,bool>)((a,b) => a >= b),
        ["Core.And"] = (Func<bool,bool,bool>)((a,b) => a && b),
        ["Core.TextEqual"] = (Func<string,string,bool>)((a,b) => a == b),
        ["Core.Add"] = (Func<float,float,float>)((a,b) => a+b)
    };
}

public sealed class CapabilityRegistry
{
    readonly RecordRuntime records;
    readonly Dictionary<string, Delegate> handlers = new(StringComparer.Ordinal);
    public CapabilityRegistry(RecordRuntime records)
    {
        this.records = records;
        foreach (var (name, handler) in StandardCapabilities.Handlers) Bind(name, handler);
    }
    public void Bind(string name, Delegate handler)
    {
        if (!records.Schema.Operations.TryGetValue(name, out var contract) || records.Schema.Records.ContainsKey(name))
            throw new ArgumentException("DH0001 not a declared capability: " + name);
        var invoke = handler.GetType().GetMethod("Invoke")!;
        var inferred = new OperationSignature(name, records.Semantic(invoke.ReturnType), invoke.GetParameters().Select(p => records.Semantic(p.ParameterType)).ToArray());
        if (!contract.Equals(inferred)) throw new ArgumentException("DH0002 host signature differs from declared capability: " + name);
        if (!handlers.TryAdd(name, handler)) throw new ArgumentException("DH0003 duplicate capability binding: " + name);
    }
    public OperationSignature Require(string name, Node at)
    {
        Reject.Unless(records.Schema.Operations.ContainsKey(name) && handlers.ContainsKey(name), "DH0004", at, "missing capability binding: " + name);
        return records.Schema.Operations[name];
    }
    public object Invoke(string name, IReadOnlyList<object> args, Node at)
    {
        var op = records.Schema.Operations[name];
        if (args.Count != op.Inputs.Count || args.Select((v,i) => v is not null && records.Native(op.Inputs[i]).IsInstanceOfType(v)).Any(ok => !ok))
            throw new DeclarationException("DH0005", at.Origin, "capability argument shape mismatch: " + name);
        for (int i = 0; i < args.Count; i++) records.ValidateValue(op.Inputs[i], args[i], at);
        object? result;
        try { result = handlers[name].DynamicInvoke(args.ToArray()); }
        catch (TargetInvocationException e) { throw new DeclarationException("DH0006", at.Origin, "capability failed: " + name + ": " + e.InnerException?.Message); }
        if (result is null || !records.Native(op.Result).IsInstanceOfType(result) || result is float f && !float.IsFinite(f))
            throw new DeclarationException("DH0007", at.Origin, "capability returned an invalid value: " + name);
        records.ValidateValue(op.Result, result, at);
        return result;
    }
}
