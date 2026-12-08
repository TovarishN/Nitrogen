using System.Reflection;
using Nitrogen.Semantic;
namespace Nitrogen.Declarative;

public sealed class ContractSchema
{
    public ContractDoc Source { get; }
    public IReadOnlyDictionary<string, RecordDecl> Records { get; }
    public IReadOnlyDictionary<string, SemanticType> Types => types;
    public IReadOnlyDictionary<string, OperationSignature> Operations => operations;
    public SemanticModule Module { get; }
    readonly Dictionary<string, SemanticType> types = new(StringComparer.Ordinal)
    {
        ["Core.Text"] = SemanticTypes.Text, ["Core.Scalar"] = SemanticTypes.Scalar, ["Core.Bool"] = SemanticTypes.Bool
    };
    readonly Dictionary<string, OperationSignature> operations = new(StringComparer.Ordinal);
    public ContractSchema(ContractDoc doc)
    {
        Source = doc;
        Reject.Unless(!doc.Name.Contains('.'), "DC0001", doc, "contract module must be an unqualified name");
        var records = new Dictionary<string, RecordDecl>(StringComparer.Ordinal);
        foreach (var item in doc.Items.Where(x => x is OpaqueDecl or RecordDecl))
        {
            string name = item is RecordDecl r ? r.Name : ((OpaqueDecl)item).Name;
            Reject.Unless(!name.Contains('.') && types.TryAdd(doc.Name + "." + name, SemanticType.Named(doc.Name, name)), "DC0002", item, "duplicate or qualified type name");
            if (item is RecordDecl record) records.Add(doc.Name + "." + name, record);
        }
        Records = records;
        foreach (var (name, record) in records)
        {
            var fields = new HashSet<string>(StringComparer.Ordinal);
            foreach (var field in record.Fields)
                Reject.Unless(!field.Name.Contains('.') && fields.Add(field.Name), "DC0003", field, "duplicate or qualified field name");
            operations.Add(name, new(name, types[name], record.Fields.Select(f => Resolve(f.Type)).ToArray()));
        }
        foreach (var c in doc.Items.OfType<CapabilityDecl>())
        {
            Reject.Unless(c.Name.StartsWith(doc.Name + ".", StringComparison.Ordinal), "DC0004", c, "capability must belong to this contract module");
            Reject.Unless(operations.TryAdd(c.Name, new(c.Name, Resolve(c.Result), c.Inputs.Select(Resolve).ToArray())), "DC0005", c, "duplicate operation");
        }
        Module = new(doc.Name, ["Core"], types.Values.Where(t => t.Module == doc.Name), operations.Values);
        foreach (var op in StandardCapabilities.Signatures) operations.Add(op.Id, op);
        // Reject recursive records before trying to map finite host constructors.
        var visiting = new HashSet<string>(); var visited = new HashSet<string>();
        foreach (string name in records.Keys) Visit(name);
        DeclarationValidator.Contract(this);
        void Visit(string name)
        {
            if (visited.Contains(name)) return;
            Reject.Unless(visiting.Add(name), "DC0006", records[name], "recursive records are outside this runtime slice");
            foreach (var f in records[name].Fields)
            {
                var type = Resolve(f.Type); if (type.Arguments.Count != 0) type = type.Arguments[0];
                if (records.ContainsKey(type.Id)) Visit(type.Id);
            }
            visiting.Remove(name); visited.Add(name);
        }
    }
    public SemanticType Resolve(TypeExpr expression) => expression switch
    {
        SequenceType s => SemanticTypes.SequenceOf(Resolve(s.Element)),
        NamedType n when types.TryGetValue(n.Name, out var type) => type,
        _ => throw new DeclarationException("DC0007", expression.Origin, "unknown type")
    };
}

public sealed class RecordRuntime
{
    public ContractSchema Schema { get; }
    readonly Dictionary<string, Type> native = new(StringComparer.Ordinal)
    {
        ["Core.Text"] = typeof(string), ["Core.Scalar"] = typeof(float), ["Core.Bool"] = typeof(bool)
    };
    readonly Dictionary<string, ConstructorInfo> constructors = new(StringComparer.Ordinal);
    readonly Dictionary<string, PropertyInfo[]> properties = new(StringComparer.Ordinal);
    readonly Dictionary<string, IReadOnlyList<(InvariantDecl Decl, BoundExpression Test)>> checks = new(StringComparer.Ordinal);
    public RecordRuntime(ContractSchema schema, ProjectionDoc projections, IReadOnlyDictionary<string, Type> targets,
        IReadOnlyDictionary<string, Type>? opaque = null)
    {
        Schema = schema;
        foreach (var (name, type) in opaque ?? new Dictionary<string, Type>())
        {
            Reject.Unless(schema.Types.ContainsKey(name) && !schema.Records.ContainsKey(name) && !name.StartsWith("Core."), "DP0001", projections, "opaque binding must name a declared opaque type");
            native.Add(name, type);
        }
        foreach (var p in projections.Items)
        {
            Reject.Unless(schema.Records.ContainsKey(p.Record) && !native.ContainsKey(p.Record), "DP0002", p, "unknown or duplicate record mapping");
            Reject.Unless(targets.ContainsKey(p.Target), "DP0003", p, "projection target is not in the host allowlist");
            native.Add(p.Record, targets[p.Target]);
        }
        Reject.Unless(schema.Types.Keys.All(native.ContainsKey), "DP0004", projections, "every record and opaque type needs a host binding");
        Reject.Unless(native.Values.Distinct().Count() == native.Count, "DP0005", projections, "distinct nominal types cannot share a native type in this runtime slice");
        foreach (var (name, record) in schema.Records)
        {
            var candidates = native[name].GetConstructors().Where(c => c.GetParameters().Length == record.Fields.Count
                && c.GetParameters().Select((p, i) => p.Name == record.Fields[i].Name && p.ParameterType == Native(schema.Resolve(record.Fields[i].Type))).All(x => x)).ToArray();
            Reject.Unless(candidates.Length == 1, "DP0006", record, "host constructor must exactly match declared field names, order and types");
            constructors.Add(name, candidates.Single());
            var getters = record.Fields.Select(f => native[name].GetProperty(f.Name)).ToArray();
            Reject.Unless(getters.Select((p,i) => p is not null && p.CanRead && p.PropertyType == Native(schema.Resolve(record.Fields[i].Type))).All(x => x), "DP0007", record, "host record needs matching readable properties");
            properties.Add(name, getters.Select(p => p!).ToArray());
        }
        var capabilities = new CapabilityRegistry(this);
        foreach (var (name, record) in schema.Records)
        {
            var variables = record.Fields.ToDictionary(f => f.Name, f => schema.Resolve(f.Type), StringComparer.Ordinal);
            checks.Add(name, record.Checks.Select(c =>
            {
                var test = ExpressionCompiler.Compile(c.Condition, variables, this, capabilities, StandardCapabilities.Names);
                Reject.Unless(test.Type.Equals(SemanticTypes.Bool), "DP0008", c, "record invariant must return Core.Bool");
                return (c, test);
            }).ToArray());
        }
    }
    public Type Native(SemanticType type)
    {
        if (type.Id == "Core.Sequence" && type.Arguments.Count == 1) return typeof(IReadOnlyList<>).MakeGenericType(Native(type.Arguments[0]));
        if (native.TryGetValue(type.Id, out var clr)) return clr;
        throw new ArgumentException("DP0004 no native type for " + type);
    }
    public SemanticType Semantic(Type clr)
    {
        if (clr.IsGenericType && clr.GetGenericTypeDefinition() == typeof(IReadOnlyList<>)) return SemanticTypes.SequenceOf(Semantic(clr.GetGenericArguments()[0]));
        var match = native.FirstOrDefault(p => p.Value == clr);
        if (match.Key is not null) return Schema.Types[match.Key];
        throw new ArgumentException("DP0009 native type is not registered: " + clr);
    }
    public (SemanticType Type, PropertyInfo Getter) Field(SemanticType type, string field, Node at)
    {
        Reject.Unless(Schema.Records.ContainsKey(type.Id), "DE0001", at, "field access needs a declared record");
        var record = Schema.Records[type.Id];
        int i = record.Fields.ToList().FindIndex(f => f.Name == field);
        Reject.Unless(i >= 0, "DE0002", at, "unknown field " + field);
        return (Schema.Resolve(record.Fields[i].Type), properties[type.Id][i]);
    }
    public void ValidateValue(SemanticType type, object? value, Node at, int depth = 0)
    {
        Reject.Unless(depth < 64 && value is not null && Native(type).IsInstanceOfType(value), "DV0001", at, "value does not match its declared runtime type");
        if (type.Equals(SemanticTypes.Scalar))
            Reject.Unless(float.IsFinite((float)value!), "DV0001", at, "scalar value must be finite");
        if (type.Id == "Core.Sequence")
        {
            foreach (object? child in (System.Collections.IEnumerable)value!) ValidateValue(type.Arguments[0], child, at, depth + 1);
        }
        if (Schema.Records.TryGetValue(type.Id, out var record))
        {
            var environment = new Dictionary<string,object>(StringComparer.Ordinal);
            for (int i = 0; i < record.Fields.Count; i++)
            {
                object? child = properties[type.Id][i].GetValue(value);
                ValidateValue(Schema.Resolve(record.Fields[i].Type), child, at, depth + 1);
                environment.Add(record.Fields[i].Name, child!);
            }
            foreach (var (decl,test) in checks[type.Id])
                Reject.Unless((bool)test.Evaluate(environment), decl.Code, decl, MetaKernel.Unquote(decl.Message));
        }
    }
    public IReadOnlyList<ProjectionHandler> Handlers => Schema.Records.Select(pair =>
        new ProjectionHandler(Schema.Operations[pair.Key], args =>
        {
            var values = pair.Value.Fields.Select((f,i) => ConvertValue(args[i], Native(Schema.Resolve(f.Type)))).ToArray();
            var env = pair.Value.Fields.Select((f,i) => (f.Name, Value: values[i])).ToDictionary(x => x.Name, x => x.Value, StringComparer.Ordinal);
            foreach (var (decl, test) in checks[pair.Key])
                if (!(bool)test.Evaluate(env)) throw new ProjectionException(decl.Code, decl.Origin, MetaKernel.Unquote(decl.Message));
            return new(Schema.Types[pair.Key], constructors[pair.Key].Invoke(values));
        })).ToArray();
    static object ConvertValue(ProjectedValue value, Type target)
    {
        if (value.Type.Id == "Core.Sequence")
        {
            var input = (IReadOnlyList<ProjectedValue>)value.Value;
            var array = Array.CreateInstance(target.GetGenericArguments()[0], input.Count);
            for (int i = 0; i < input.Count; i++) array.SetValue(ConvertValue(input[i], target.GetGenericArguments()[0]), i);
            return array;
        }
        if (!target.IsInstanceOfType(value.Value)) throw new ArgumentException("DP0010 projection value has wrong native type");
        return value.Value;
    }
}
