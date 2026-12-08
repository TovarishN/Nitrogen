using System.Text.Json;
using Xunit;
namespace Nitrogen.Declarative.Tests;
public sealed class ProgramArtifactTests
{
    static (ContractSchema Schema,MachineDoc Machine) Counter()
    {
        return Read(SourceRoot());
        static (ContractSchema,MachineDoc) Read(string path)=>
            (new ContractSchema(MetaKernel.Contract(File.ReadAllText(Path.Combine(path,"counter.contracts")),"counter.contracts")),MetaKernel.Machine(File.ReadAllText(Path.Combine(path,"counter.machine")),"counter.machine"));
    }
    static string SourceRoot([System.Runtime.CompilerServices.CallerFilePath]string path="")=>Path.GetFullPath("../examples/Counter",Path.GetDirectoryName(path)!);
    [Fact] public void Checked_artifact_roundtrip_retains_machine_and_origins()
    {
        var (schema,machine)=Counter();var read=ProgramArtifact.Read(ProgramArtifact.Export(schema,machine));
        Assert.Equal(machine.Name,read.Machine.Name);Assert.Equal(machine.Transitions.Count,read.Machine.Transitions.Count);
        Assert.Equal(machine.Transitions[0].Origin.Path,read.Machine.Transitions[0].Origin.Path);
        Assert.Equal(machine.Transitions[0].Origin.Span,read.Machine.Transitions[0].Origin.Span);
        Assert.Equal(Guid.Empty,read.Machine.Transitions[0].Origin.SnapshotId);
        Assert.Equal(schema.Operations.Keys.Order(),read.Schema.Operations.Keys.Order());
    }
    [Fact] public void Bad_artifact_rejects_before_admission()
    {
        var (schema,machine)=Counter();string json=ProgramArtifact.Export(schema,machine).GetRawText();
        using var doc=JsonDocument.Parse(json.Replace("Core.Scalar","Missing.Type"));
        Assert.ThrowsAny<ArgumentException>(()=>ProgramArtifact.Read(doc.RootElement));
    }
}
