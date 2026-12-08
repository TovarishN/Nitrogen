using Nitrogen.Semantic;
namespace Nitrogen.Declarative;

/// <summary>Host-independent checks shared by runtime admission and editor analysis. No delegates execute.</summary>
public static class DeclarationValidator
{
    public static void Contract(ContractSchema schema)
    {
        foreach (var record in schema.Records.Values)
        {
            var variables = record.Fields.ToDictionary(f => f.Name, f => schema.Resolve(f.Type));
            foreach (var check in record.Checks)
                Reject.Unless(Expression(check.Condition,variables,schema,StandardCapabilities.Names).Equals(SemanticTypes.Bool),
                    "DP0008",check,"record invariant must return Core.Bool");
        }
    }
    public static void Projections(ProjectionDoc doc, ContractSchema schema)
    {
        var mapped = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in doc.Items)
            Reject.Unless(schema.Records.ContainsKey(p.Record) && mapped.Add(p.Record),"DP0002",p,"unknown or duplicate record mapping");
        Reject.Unless(schema.Records.Keys.All(mapped.Contains),"DP0004",doc,"every declared record needs a projection");
    }
    public static void Machine(MachineDoc source, ContractSchema schema)
    {
        var eventType = schema.Resolve(source.Event);
        Reject.Unless(schema.Records.ContainsKey(eventType.Id),"DM0001",source.Event,"event must be a declared record");
        var allowed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var r in source.Requires)
        {
            Reject.Unless(allowed.Add(r.Name),"DM0002",r,"duplicate capability request");
            Reject.Unless(schema.Operations.ContainsKey(r.Name) && !schema.Records.ContainsKey(r.Name),"DH0004",r,"unknown capability: " + r.Name);
        }
        var variables = new Dictionary<string,SemanticType>(StringComparer.Ordinal);
        foreach (var f in source.Variables)
            Reject.Unless(f.Name != "event" && !f.Name.Contains('.') && variables.TryAdd(f.Name,schema.Resolve(f.Type)),"DM0003",f,"duplicate or reserved variable");
        var env = new Dictionary<string,SemanticType>(variables) { ["event"] = eventType };
        var states = new HashSet<string>(StringComparer.Ordinal);
        foreach (var state in source.States) Reject.Unless(!state.Name.Contains('.') && states.Add(state.Name),"DM0004",state,"duplicate or qualified state");
        Reject.Unless(states.Contains(source.Initial.Name),"DM0005",source.Initial,"unknown initial state");
        Reject.Unless(states.Count <= 32 && source.Transitions.Count <= 256,"DM0006",source,"machine exceeds limits");
        var transitions = new HashSet<(string,string)>();
        foreach (var t in source.Transitions)
        {
            Reject.Unless(states.Contains(t.From.Name) && states.Contains(t.To.Name),"DM0007",t,"unknown transition state");
            string ev = MetaKernel.Unquote(t.Event);
            Reject.Unless(ev.Length > 0,"DM0008",t,"event name cannot be empty");
            Reject.Unless(transitions.Add((t.From.Name,ev)),"DM0009",t,"ambiguous transition");
            foreach (var action in t.Actions) Action(action);
        }
        foreach (var guard in source.Guards) Action(guard);
        void Action(ActionDecl action)
        {
            var type = Expression(action is SetAction s ? s.Value : ((GuardAction)action).Condition,env,schema,allowed);
            if (action is SetAction set)
                Reject.Unless(variables.TryGetValue(set.Name,out var target) && target.Equals(type),"DM0010",set,"assignment target or type mismatch");
            else Reject.Unless(type.Equals(SemanticTypes.Bool),"DM0011",action,"guard must return Core.Bool");
        }
    }
    public static SemanticType Expression(Expr expr,IReadOnlyDictionary<string,SemanticType> vars,ContractSchema schema,IReadOnlySet<string> allowed,int depth=0)
    {
        Reject.Unless(depth < 64,"DE0003",expr,"expression exceeds nesting limit");
        switch (expr)
        {
            case NumberExpr n: Reject.Unless(float.IsFinite(n.Value),"DE0004",n,"number must be finite"); return SemanticTypes.Scalar;
            case TextExpr: return SemanticTypes.Text;
            case BooleanExpr: return SemanticTypes.Bool;
            case ReferenceExpr r:
                var path = r.Path.Split('.');
                Reject.Unless(vars.ContainsKey(path[0]),"DE0005",r,"unknown variable " + path[0]);
                var type = vars[path[0]];
                foreach (string field in path.Skip(1))
                {
                    Reject.Unless(schema.Records.ContainsKey(type.Id),"DE0001",r,"field access needs a record");
                    var found = schema.Records[type.Id].Fields.FirstOrDefault(f => f.Name == field);
                    Reject.Unless(found is not null,"DE0002",r,"unknown field " + field);
                    type = schema.Resolve(found!.Type);
                }
                return type;
            case CallExpr c:
                Reject.Unless(allowed.Contains(c.Operation),"DE0007",c,"capability was not requested: " + c.Operation);
                Reject.Unless(schema.Operations.ContainsKey(c.Operation) && !schema.Records.ContainsKey(c.Operation),"DH0004",c,"unknown capability");
                var signature = schema.Operations[c.Operation];
                var arguments = c.Arguments.Select(a => Expression(a,vars,schema,allowed,depth+1)).ToArray();
                Reject.Unless(arguments.Length == signature.Inputs.Count && arguments.Select((t,i) => t.Equals(signature.Inputs[i])).All(x=>x),"DE0008",c,"capability argument types differ");
                return signature.Result;
            default: throw new DeclarationException("DE0009",expr.Origin,"unsupported expression");
        }
    }
}
