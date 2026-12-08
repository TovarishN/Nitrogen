using System.Runtime.CompilerServices;
using Nitrogen.Declarative;
using Nitrogen.Declarative.Workspace;
using Nitrogen.Workspace;
namespace Nitrogen.Examples.Counter;
public static class CounterEditor
{
    static string Root([CallerFilePath]string file="")=>Path.GetDirectoryName(file)!;
    public static Semantic.SemanticModule Module => MetaKernel.Module;
    public static DocumentDiagnosticProvider Diagnostics { get; } = new ProgramDiagnostics(Root(),"counter.contracts","counter.projections","counter.machine").Provider;
}
