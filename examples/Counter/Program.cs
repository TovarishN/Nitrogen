using Nitrogen.Declarative;
using Nitrogen.Examples.Counter;
var root = AppContext.BaseDirectory;
var counter = CounterApplication.Load(root);
counter.Apply("add",new Tick(3));
counter.Apply("add",new Tick(4));
Console.WriteLine($"Counter: {counter.Values["count"]}");
if ((float)counter.Values["count"] != 7) throw new InvalidOperationException("counter smoke failed");

namespace Nitrogen.Examples.Counter
{
    public sealed record Tick(float Amount);
    public static class CounterApplication
    {
        public static MachineInstance Load(string root)
        {
            string Read(string name) => File.ReadAllText(Path.Combine(root,name));
            var schema = new ContractSchema(MetaKernel.Contract(Read("counter.contracts"),Path.Combine(root,"counter.contracts")));
            var maps = MetaKernel.Projections(Read("counter.projections"),Path.Combine(root,"counter.projections"));
            var records = new RecordRuntime(schema,maps,new Dictionary<string,Type> { ["Tick"] = typeof(Tick) });
            var definition = new MachineDefinition(MetaKernel.Machine(Read("counter.machine"),Path.Combine(root,"counter.machine")),records,new CapabilityRegistry(records));
            return definition.Create(new Dictionary<string,object> { ["count"] = 0f });
        }
    }
}
