using Nitrogen.Semantic;
namespace Nitrogen.Declarative;

public sealed record BoundExpression(SemanticType Type, Func<IReadOnlyDictionary<string, object>, object> Evaluate);
public static class ExpressionCompiler
{
    public static BoundExpression Compile(Expr expr, IReadOnlyDictionary<string, SemanticType> variables,
        RecordRuntime records, CapabilityRegistry capabilities, IReadOnlySet<string> allowed, int depth = 0)
    {
        Reject.Unless(depth < 64, "DE0003", expr, "expression exceeds nesting limit");
        switch (expr)
        {
            case NumberExpr n:
                Reject.Unless(float.IsFinite(n.Value), "DE0004", n, "number must be finite");
                return new(SemanticTypes.Scalar, _ => n.Value);
            case TextExpr t: return new(SemanticTypes.Text, _ => MetaKernel.Unquote(t.Value));
            case BooleanExpr b: return new(SemanticTypes.Bool, _ => b.Value == "true");
            case ReferenceExpr r:
            {
                var path = r.Path.Split('.');
                Reject.Unless(variables.ContainsKey(path[0]), "DE0005", r, "unknown variable " + path[0]);
                var type = variables[path[0]];
                var getters = new List<System.Reflection.PropertyInfo>();
                foreach (string field in path.Skip(1))
                {
                    var next = records.Field(type, field, r); type = next.Type; getters.Add(next.Getter);
                }
                return new(type, values =>
                {
                    object value = values[path[0]];
                    foreach (var getter in getters) value = getter.GetValue(value) ?? throw new ArgumentException("DE0006 null record field");
                    return value;
                });
            }
            case CallExpr c:
            {
                Reject.Unless(allowed.Contains(c.Operation), "DE0007", c, "capability was not requested: " + c.Operation);
                var signature = capabilities.Require(c.Operation, c);
                var args = c.Arguments.Select(a => Compile(a, variables, records, capabilities, allowed, depth + 1)).ToArray();
                Reject.Unless(args.Length == signature.Inputs.Count && args.Select((a,i) => a.Type.Equals(signature.Inputs[i])).All(x => x), "DE0008", c, "capability argument types differ: " + c.Operation);
                return new(signature.Result, env => capabilities.Invoke(c.Operation, args.Select(a => a.Evaluate(env)).ToArray(), c));
            }
            default: throw new DeclarationException("DE0009", expr.Origin, "unsupported expression");
        }
    }
}
