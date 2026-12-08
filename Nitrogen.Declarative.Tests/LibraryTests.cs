using System.Runtime.CompilerServices;
using Nitrogen.Declarative.Workspace;
using Nitrogen.Examples.Counter;
using Nitrogen.LanguageService;
using Nitrogen.Workspace;
using Xunit;
namespace Nitrogen.Declarative.Tests;
public sealed class LibraryTests
{
    static string Root([CallerFilePath]string file="")=>Path.GetFullPath("../examples/Counter",Path.GetDirectoryName(file)!);
    static MachineInstance Counter()=>CounterApplication.Load(Root());
    [Fact] public void Independent_consumer_uses_library_assembly()
    {
        Assert.NotEqual(typeof(CounterApplication).Assembly,typeof(MetaKernel).Assembly);
        var counter=Counter();counter.Apply("add",new Tick(3));counter.Apply("add",new Tick(4));
        Assert.Equal(7f,counter.Values["count"]);
    }
    [Fact] public void Rejection_is_atomic()
    {
        var counter=Counter();counter.Apply("add",new Tick(3));
        Assert.Equal("DM0015",Assert.Throws<DeclarationException>(()=>counter.Apply("reject",new Tick(9))).Code);
        Assert.Equal(3f,counter.Values["count"]);Assert.Equal("Ready",counter.State);
    }
    [Fact] public void Nonfinite_native_events_reject_before_state_change()
    {
        var counter=Counter(); Assert.Equal("DV0001",Assert.Throws<DeclarationException>(()=>counter.Apply("add",new Tick(float.NaN))).Code);
        Assert.Equal(0f,counter.Values["count"]);
    }
    [Theory]
    [InlineData("set count = \"bad\";","DM0010")]
    [InlineData("require event.Amount;","DM0011")]
    [InlineData("set count = event.Unknown;","DE0002")]
    public void Static_machine_checks_do_not_need_host_types(string action,string code)
    {
        var root=Root();var schema=new ContractSchema(MetaKernel.Contract(File.ReadAllText(Path.Combine(root,"counter.contracts")),"c.contracts"));
        string machine=$"machine M event Counter.Tick {{ count: Core.Scalar; initial Idle; state Idle; on \"tick\" in Idle -> Idle {{ {action} }} }}";
        Assert.Equal(code,Assert.Throws<DeclarationException>(()=>DeclarationValidator.Machine(MetaKernel.Machine(machine,"m.machine"),schema)).Code);
    }
    [Fact] public void Contract_invariant_is_checked_without_native_constructor()
    {
        const string contract="contract C { record R { X: Core.Scalar; check XX0001 \"bad\" when X; } }";
        Assert.Equal("DP0008",Assert.Throws<DeclarationException>(()=>new ContractSchema(MetaKernel.Contract(contract,"c.contracts"))).Code);
    }
    [Fact] public async Task Workspace_uses_current_unsaved_text_and_clears_after_fix()
    {
        string root=Root(),path=Path.Combine(root,"counter.machine");var inputs=WorkspaceInputReader.Read(root);
        using var session=new DocumentAnalysisSession();var original=inputs.Files[path];
        var edited=original with { Text=original.Text.Replace("set count = Core.Add(count, event.Amount);","set count = \"bad\";"),Version=original.Version+1 };
        var result=await session.AnalyzeAsync(edited,inputs,default);
        Assert.Contains(result.Diagnostics,d=>d.Code=="DM0010" && d.Location.Path==path && d.IsError);
        Assert.DoesNotContain((await session.AnalyzeAsync(original with {Version=edited.Version+1},inputs,default)).Diagnostics,d=>d.IsError);
    }
    [Fact] public void Language_service_didChange_updates_and_close_clears_diagnostics()
    {
        string root=Root(),path=Path.Combine(root,"counter.machine"),uri=new Uri(path).AbsoluteUri;
        string source=File.ReadAllText(path);
        using var service=new NitrogenLanguageService(new LanguageRegistry());service.ConfigureWorkspace(root);service.IndexWorkspace(root);
        service.Open(uri,1,source);
        Assert.DoesNotContain(service.Diagnostics(uri),d=>d.Severity==ServiceSeverity.Error);
        service.Change(uri,2,source.Replace("set count = Core.Add(count, event.Amount);","set count = \"bad\";"));
        Assert.Contains(service.Diagnostics(uri),d=>d.Code=="DM0010");
        service.Change(uri,3,source);Assert.DoesNotContain(service.Diagnostics(uri),d=>d.Code=="DM0010");
        service.Close(uri);Assert.DoesNotContain(service.Diagnostics(uri),d=>d.Code=="DM0010");
    }
    [Fact] public async Task Declared_capabilities_are_typechecked_without_executing_host_operations()
    {
        string root=Root(),path=Path.Combine(root,"counter.machine");var inputs=WorkspaceInputReader.Read(root);
        var original=inputs.Files[path];
        var edited=original with { Text=original.Text.Replace("requires Core.Add;","requires Counter.Fail; requires Core.Add;").Replace("set count = Core.Add(count, event.Amount);","set count = Counter.Fail(count);"),Version=original.Version+1 };
        using var session=new DocumentAnalysisSession();
        Assert.DoesNotContain((await session.AnalyzeAsync(edited,inputs,default)).Diagnostics,d=>d.IsError);
        // Counter.Fail has no host binding. Successful analysis is schema-only, not runtime invocation.
    }
}
