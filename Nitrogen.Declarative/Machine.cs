using System.Collections.ObjectModel;
using Nitrogen.Semantic;
namespace Nitrogen.Declarative;

public sealed class MachineDefinition
{
    internal sealed record Step(ActionDecl Source, BoundExpression Value, string? Destination);
    internal sealed record Transition(TransitionDecl Source, IReadOnlyList<Step> Steps);
    internal readonly Dictionary<(string State, string Event), Transition> Transitions = new();
    internal readonly IReadOnlyList<Step> Guards;
    internal readonly RecordRuntime Records;
    internal readonly SemanticType EventType;
    internal readonly IReadOnlyDictionary<string, SemanticType> Variables;
    public MachineDoc Source { get; }
    public MachineDefinition(MachineDoc source, RecordRuntime records, CapabilityRegistry capabilities)
    {
        DeclarationValidator.Machine(source, records.Schema);
        Source = source; Records = records;
        EventType = records.Schema.Resolve(source.Event);
        Reject.Unless(records.Schema.Records.ContainsKey(EventType.Id), "DM0001", source.Event, "event must be a declared record");
        var allowed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var r in source.Requires)
        {
            Reject.Unless(allowed.Add(r.Name), "DM0002", r, "duplicate capability request");
            capabilities.Require(r.Name, r);
        }
        var variables = new Dictionary<string, SemanticType>(StringComparer.Ordinal);
        foreach (var f in source.Variables)
            Reject.Unless(f.Name != "event" && !f.Name.Contains('.') && variables.TryAdd(f.Name, records.Schema.Resolve(f.Type)), "DM0003", f, "duplicate or reserved variable name");
        Variables = variables;
        var environment = new Dictionary<string, SemanticType>(variables) { ["event"] = EventType };
        var states = new HashSet<string>(StringComparer.Ordinal);
        foreach (var state in source.States) Reject.Unless(!state.Name.Contains('.') && states.Add(state.Name), "DM0004", state, "duplicate or qualified state");
        Reject.Unless(states.Contains(source.Initial.Name), "DM0005", source.Initial, "unknown initial state");
        Reject.Unless(states.Count <= 32 && source.Transitions.Count <= 256, "DM0006", source, "machine exceeds state or transition limit");
        Guards = source.Guards.Select(CompileStep).ToArray();
        foreach (var t in source.Transitions)
        {
            Reject.Unless(states.Contains(t.From.Name) && states.Contains(t.To.Name), "DM0007", t, "unknown transition state");
            string eventName = MetaKernel.Unquote(t.Event);
            Reject.Unless(eventName.Length > 0, "DM0008", t, "event name cannot be empty");
            Reject.Unless(Transitions.TryAdd((t.From.Name, eventName), new(t, t.Actions.Select(CompileStep).ToArray())), "DM0009", t, "ambiguous transition for state and event");
        }
        Step CompileStep(ActionDecl action)
        {
            var expr = action is SetAction s ? s.Value : ((GuardAction)action).Condition;
            var value = ExpressionCompiler.Compile(expr, environment, records, capabilities, allowed);
            if (action is SetAction set)
                Reject.Unless(variables.TryGetValue(set.Name, out var target) && target.Equals(value.Type), "DM0010", set, "assignment target or type mismatch");
            else Reject.Unless(value.Type.Equals(SemanticTypes.Bool), "DM0011", action, "guard must return Core.Bool");
            return new(action, value, (action as SetAction)?.Name);
        }
    }
    public MachineInstance Create(IReadOnlyDictionary<string, object> initial) => new(this, initial);
}

public sealed class MachineInstance
{
    readonly MachineDefinition definition;
    Dictionary<string, object> values;
    public string State { get; private set; }
    public IReadOnlyDictionary<string, object> Values => new ReadOnlyDictionary<string, object>(values);
    internal MachineInstance(MachineDefinition definition, IReadOnlyDictionary<string, object> initial)
    {
        this.definition = definition;
        Reject.Unless(initial.Count == definition.Variables.Count && definition.Variables.All(p => initial.TryGetValue(p.Key, out var v)
            && v is not null && definition.Records.Native(p.Value).IsInstanceOfType(v) && (v is not float f || float.IsFinite(f))),
            "DM0012", definition.Source, "session initial values must exactly match the declared variables");
        foreach (var pair in definition.Variables) definition.Records.ValidateValue(pair.Value, initial[pair.Key], definition.Source);
        values = new(initial, StringComparer.Ordinal); State = definition.Source.Initial.Name;
    }
    public void Apply(string eventName, object input)
    {
        Reject.Unless(input is not null && definition.Records.Native(definition.EventType).IsInstanceOfType(input), "DM0013", definition.Source, "event value has the wrong native type");
        Reject.Unless(definition.Transitions.ContainsKey((State, eventName)), "DM0014", definition.Source, "event is not allowed in state " + State + ": " + eventName);
        definition.Records.ValidateValue(definition.EventType, input, definition.Source);
        var transition = definition.Transitions[(State, eventName)];
        var staged = new Dictionary<string, object>(values, StringComparer.Ordinal) { ["event"] = input! };
        foreach (var step in definition.Guards.Concat(transition.Steps))
        {
            object result = step.Value.Evaluate(staged);
            if (step.Destination is { } target)
            {
                definition.Records.ValidateValue(definition.Variables[target], result, step.Source);
                staged[target] = result;
            }
            else Reject.Unless((bool)result, "DM0015", step.Source, "transition guard rejected the event");
        }
        staged.Remove("event");
        values = staged; State = transition.Source.To.Name;
    }
}
