using Nitrogen.Semantic;
namespace Nitrogen.Declarative;

public sealed record RecordData(string Type, IReadOnlyDictionary<string,ProjectedValue> Fields);
/// <summary>Validate record construction and invariants without application constructors, getters or capabilities.</summary>
public static class StructuralProjection
{
    public static IReadOnlyList<ProjectionHandler> Handlers(ContractSchema schema) => schema.Records.Select(pair =>
        new ProjectionHandler(schema.Operations[pair.Key], args =>
        {
            var env = pair.Value.Fields.Select((f,i)=>(f.Name,Value:args[i])).ToDictionary(x=>x.Name,x=>x.Value);
            foreach (var check in pair.Value.Checks)
                if (!(bool)Evaluate(check.Condition,env)) throw new ProjectionException(check.Code,InputOrigin(check.Condition,pair.Value,args,check.Origin),
                    MetaKernel.Unquote(check.Message) + $" (constraint {check.Origin.Path}:{check.Origin.Span.Start})");
            return new(schema.Types[pair.Key],new RecordData(pair.Key,env));
        })).ToArray();
    static SourceOrigin InputOrigin(Expr expr,RecordDecl record,IReadOnlyList<ProjectedValue> args,SourceOrigin fallback)
    {
        var reference = References(expr).FirstOrDefault();
        if (reference is not null)
        {
            int index = record.Fields.ToList().FindIndex(f=>f.Name==reference.Split('.')[0]);
            if (index >= 0 && args[index].Origins.Count > 0) return args[index].Origins[0];
        }
        return args.SelectMany(a=>a.Origins).FirstOrDefault(fallback);
    }
    static IEnumerable<string> References(Expr expr) => expr switch
    {
        ReferenceExpr r => [r.Path],
        CallExpr c => c.Arguments.SelectMany(References),
        _ => []
    };
    static object Evaluate(Expr expr,IReadOnlyDictionary<string,ProjectedValue> env)
    {
        switch (expr)
        {
            case NumberExpr n: return n.Value;
            case TextExpr t: return MetaKernel.Unquote(t.Value);
            case BooleanExpr b: return b.Value == "true";
            case ReferenceExpr r:
                var path = r.Path.Split('.'); var value = env[path[0]];
                foreach (var f in path.Skip(1)) value = ((RecordData)value.Value).Fields[f];
                return value.Value;
            case CallExpr c:
                // ContractSchema already restricts invariants to exact standard pure operations.
                var result = StandardCapabilities.Handlers[c.Operation].DynamicInvoke(c.Arguments.Select(a=>Evaluate(a,env)).ToArray())!;
                if (result is float computed && !float.IsFinite(computed)) throw new ProjectionException("DH0007",c.Origin,"non-finite invariant result");
                return result;
            default: throw new ProjectionException("DE0009",expr.Origin,"unsupported expression");
        }
    }
}
