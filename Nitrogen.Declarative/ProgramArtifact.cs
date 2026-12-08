using System.Text.Json;
using Nitrogen;
using Nitrogen.Semantic;
namespace Nitrogen.Declarative;

public sealed record AdmittedProgram(ContractSchema Schema,MachineDoc Machine);

// Versioned data is parsed here; authored languages still use the Nitrogen/HIR path.
public static class ProgramArtifact
{
    public static JsonElement Export(ContractSchema schema, MachineDoc machine)
    {
        DeclarationValidator.Machine(machine,schema);
        return JsonSerializer.SerializeToElement(new {
            records=schema.Records.Select(p=>new { name=p.Key,fields=p.Value.Fields.Select(f=>new {name=f.Name,type=Type(schema.Resolve(f.Type))}),
                checks=p.Value.Checks.Select(c=>new {code=c.Code,message=c.Message,condition=Expression(c.Condition),origin=Origin(c)}) }),
            opaque=schema.Source.Items.OfType<OpaqueDecl>().Select(o=>schema.Source.Name+"."+o.Name),
            capabilities=schema.Operations.Values.Where(o=>!schema.Records.ContainsKey(o.Id)).Select(o=>new {name=o.Id,inputs=o.Inputs.Select(Type),result=Type(o.Result)}),
            machine=new {name=machine.Name,eventType=Type(schema.Resolve(machine.Event)),requires=machine.Requires.Select(r=>r.Name),
                variables=machine.Variables.Select(f=>new {name=f.Name,type=Type(schema.Resolve(f.Type))}),
                guards=machine.Guards.Select(Action),initial=machine.Initial.Name,states=machine.States.Select(s=>s.Name),
                transitions=machine.Transitions.Select(t=>new { @event=MetaKernel.Unquote(t.Event),from=t.From.Name,to=t.To.Name,actions=t.Actions.Select(Action),origin=Origin(t) }) }
        });
    }
    static string Type(SemanticType type)=>type.Id=="Core.Sequence" ? "sequence "+Type(type.Arguments.Single()) : type.Id;
    static object Origin(Node node)=>new {path=node.Origin.Path,start=node.Origin.Span.Start,length=node.Origin.Span.Length};
    static object Expression(Expr expression)=>expression switch
    {
        NumberExpr n=>new {kind="number",value=(object)n.Value,origin=Origin(n)},
        TextExpr t=>new {kind="text",value=(object)MetaKernel.Unquote(t.Value),origin=Origin(t)},
        BooleanExpr b=>new {kind="bool",value=(object)(b.Value=="true"),origin=Origin(b)},
        ReferenceExpr r=>new {kind="reference",path=r.Path,origin=Origin(r)},
        CallExpr c=>new {kind="call",operation=c.Operation,arguments=c.Arguments.Select(Expression),origin=Origin(c)},
        _=>throw new ArgumentException("unsupported portable expression")
    };
    static object Action(ActionDecl action)=>action switch
    {
        GuardAction g=>new {kind="guard",expression=Expression(g.Condition),origin=Origin(g)},
        SetAction s=>new {kind="set",name=s.Name,expression=Expression(s.Value),origin=Origin(s)},
        _=>throw new ArgumentException("unsupported portable action")
    };
    public static AdmittedProgram Read(JsonElement data)
    {
        try { return ReadCore(data); }
        catch(DeclarationException) {throw;}
        catch(ArgumentException) {throw;}
        catch(Exception e) when(e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException)
        {throw new ArgumentException("PA0001 malformed program artifact: "+e.Message,e);}
    }
    static AdmittedProgram ReadCore(JsonElement data)
    {
        if(data.GetRawText().Length>524288)throw new ArgumentException("PA0001 program exceeds target size limit");
        var machine=data.GetProperty("machine");string eventType=Text(machine,"eventType");
        int split=eventType.IndexOf('.');if(split<1)throw new ArgumentException("PA0001 qualified event type required");
        string module=eventType[..split];var items=new List<Declaration>();
        foreach(var name in Array(data,"opaque",128))items.Add(new OpaqueDecl(Local(String(name))));
        foreach(var record in Array(data,"records",128))
            items.Add(new RecordDecl(Local(Text(record,"name")),Array(record,"fields",128).Select(Field).ToArray(),
                Array(record,"checks",128).Select(c=>At(new InvariantDecl(Text(c,"code"),Text(c,"message"),Expr(c.GetProperty("condition"))),c)).ToArray()));
        var core=new HashSet<string>();
        foreach(var capability in Array(data,"capabilities",256))
        {
            string name=Text(capability,"name"),result=Text(capability,"result");var inputs=Array(capability,"inputs",32).Select(String).ToArray();
            if(name.StartsWith("Core.",StringComparison.Ordinal))
            {
                var expected=StandardCapabilities.Signatures.FirstOrDefault(o=>o.Id==name);
                if(!core.Add(name)||expected is null||Type(expected.Result)!=result||!expected.Inputs.Select(Type).SequenceEqual(inputs))
                    throw new ArgumentException("PA0002 unsupported Core capability signature: "+name);
            }
            else items.Add(new CapabilityDecl(name,inputs.Select(ReadType).ToArray(),ReadType(result)));
        }
        if(!StandardCapabilities.Names.SetEquals(core))throw new ArgumentException("PA0002 incomplete Core signatures");
        var schema=new ContractSchema(new ContractDoc(module,items));
        var doc=new MachineDoc(Text(machine,"name"),ReadType(eventType),
            Array(machine,"requires",256).Select(r=>new Requirement(String(r))).ToArray(),
            Array(machine,"variables",128).Select(Field).ToArray(),Array(machine,"guards",128).Select(Action).ToArray(),
            new StateRef(Text(machine,"initial")),Array(machine,"states",32).Select(v=>new StateDecl(String(v))).ToArray(),
            Array(machine,"transitions",256).Select(t=>At(new TransitionDecl(Quote(Text(t,"event")),new(Text(t,"from")),new(Text(t,"to")),Array(t,"actions",256).Select(Action).ToArray()),t)).ToArray());
        DeclarationValidator.Machine(doc,schema);
        return new(schema,doc);
        string Local(string name)
        {
            if(!name.StartsWith(module+".",StringComparison.Ordinal))throw new ArgumentException("PA0001 foreign record/opaque type");
            return name[(module.Length+1)..];
        }
    }
    static JsonElement[] Array(JsonElement owner,string field,int max)
    {
        var value=owner.GetProperty(field);
        if(value.ValueKind!=JsonValueKind.Array||value.GetArrayLength()>max)throw new ArgumentException("PA0001 invalid/oversized "+field);
        return value.EnumerateArray().ToArray();
    }
    static string String(JsonElement value)=>value.GetString()??throw new ArgumentException("PA0001 null text");
    static string Text(JsonElement owner,string field)=>String(owner.GetProperty(field));
    static string Quote(string value)=>"\""+value+"\"";
    static FieldDecl Field(JsonElement data)=>new(Text(data,"name"),ReadType(Text(data,"type")));
    static TypeExpr ReadType(string type)=>type.StartsWith("sequence ",StringComparison.Ordinal)?new SequenceType(new NamedType(type[9..])):new NamedType(type);
    static T At<T>(T node,JsonElement data) where T:Node
    {
        if(data.TryGetProperty("origin",out var origin))
        {
            int start=origin.GetProperty("start").GetInt32(),length=origin.GetProperty("length").GetInt32();
            if(start<0||length<0||start>65536||length>65536-start)throw new ArgumentException("PA0001 invalid origin span");
            node.Origin=new(Text(origin,"path"),Guid.Empty,-1,new TextSpan(start,length));
        }
        return node;
    }
    static Expr Expr(JsonElement data,int depth=0)
    {
        if(depth>=64)throw new ArgumentException("PA0001 expression nesting limit");
        Expr expression=Text(data,"kind") switch {
            "number"=>new NumberExpr(data.GetProperty("value").GetSingle()),
            "text"=>new TextExpr(Quote(Text(data,"value"))),
            "bool"=>new BooleanExpr(data.GetProperty("value").GetBoolean()?"true":"false"),
            "reference"=>new ReferenceExpr(Text(data,"path")),
            "call"=>new CallExpr(Text(data,"operation"),Array(data,"arguments",32).Select(a=>Expr(a,depth+1)).ToArray()),
            _=>throw new ArgumentException("PA0001 unsupported expression")};
        return At(expression,data);
    }
    static ActionDecl Action(JsonElement data)=>At<ActionDecl>(Text(data,"kind") switch {
        "guard"=>new GuardAction(Expr(data.GetProperty("expression"))),
        "set"=>new SetAction(Text(data,"name"),Expr(data.GetProperty("expression"))),
        _=>throw new ArgumentException("PA0001 unsupported action")},data);
}
