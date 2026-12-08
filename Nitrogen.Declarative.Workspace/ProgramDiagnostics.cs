using Nitrogen.Semantic;
using Nitrogen.Workspace;
namespace Nitrogen.Declarative.Workspace;

/// <summary>Schema-level analysis of a related module set using only the supplied editor snapshot.</summary>
public sealed class ProgramDiagnostics
{
    readonly string root, contract, projections, machine;
    readonly Func<DocumentDiagnosticContext,ContractSchema,IReadOnlyList<AnalysisIssue>>? consumer;
    public ProgramDiagnostics(string root,string contract,string projections,string machine,
        Func<DocumentDiagnosticContext,ContractSchema,IReadOnlyList<AnalysisIssue>>? consumer = null)
    {
        this.root = Path.GetFullPath(root); this.contract=contract; this.projections=projections; this.machine=machine; this.consumer=consumer;
        Provider = new(Analyze);
    }
    public DocumentDiagnosticProvider Provider { get; }
    IReadOnlyList<AnalysisIssue> Analyze(DocumentDiagnosticContext context)
    {
        string path = context.Document.Path;
        try
        {
            var c = Input(contract);
            var schema = new ContractSchema(MetaKernel.Contract(c.Text,c.Path));
            var p = Input(projections);
            DeclarationValidator.Projections(MetaKernel.Projections(p.Text,p.Path),schema);
            var m = Input(machine);
            DeclarationValidator.Machine(MetaKernel.Machine(m.Text,m.Path),schema);
            return consumer?.Invoke(context,schema) ?? [];
        }
        catch (DeclarationException e) { return [Issue(e.Code,e.Origin,e.Message)]; }
        catch (DocumentCompilationException e) { return e.Diagnostics.Select(d=>Issue(d.Code,d.Origin,d.Message)).ToArray(); }
        catch (SemanticCompositionException e) { return [Issue("DW0003",new(path,Guid.Empty,-1,default),e.Message)]; }
        DocumentInput Input(string relative)
        {
            string target = Path.GetFullPath(relative,root);
            if (context.Inputs.Files.TryGetValue(target,out var input)) return input;
            throw new DeclarationException("DW0002",new(path,Guid.Empty,-1,default),"missing module input: " + target);
        }
        AnalysisIssue Issue(string code,SourceOrigin origin,string message) => new(code,message,new(origin.Path,origin.Span.Start,origin.Span.Length),[],"nitrogen:declarative",true);
    }
}
