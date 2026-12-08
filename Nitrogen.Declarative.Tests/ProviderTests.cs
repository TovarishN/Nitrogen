using System.Text.Json;
using Nitrogen.Workspace;
using Nitrogen.LanguageService;
using Xunit;
namespace Nitrogen.Declarative.Tests;
public sealed class ProviderTests
{
    [Fact] public async Task Provider_exceptions_are_diagnostics_and_subsequent_edits_recover()
    {
        var root=Directory.CreateTempSubdirectory("nitrogen-provider-");
        try
        {
            File.WriteAllText(Path.Combine(root.FullName,"Check.ngr"),"syntax module Check { token Word = ['a'..'z']+; syntax Document = Value:Word; }");
            File.WriteAllText(Path.Combine(root.FullName,"Helper.cs"),"""
                using Nitrogen.Workspace;
                public static class Helper {
                  public static DocumentDiagnosticProvider Diagnostics { get; } = new(c =>
                    c.Document.Text == "bad" ? throw new System.InvalidOperationException("test validator failure") : []);
                }
                """);
            File.WriteAllText(Path.Combine(root.FullName,"nitrogen.json"),JsonSerializer.Serialize(new { languages=new[] { new { name="Check",extensions=new[]{".check"},grammars=new[]{"Check.ngr"},start="Check.Document",sources=new[]{"Helper.cs"} } } }));
            string path=Path.Combine(root.FullName,"input.check");File.WriteAllText(path,"good");
            var inputs=WorkspaceInputReader.Read(root.FullName);using var session=new DocumentAnalysisSession();
            var bad=inputs.Files[path] with { Text="bad",Version=2 };
            Assert.Contains((await session.AnalyzeAsync(bad,inputs,default)).Diagnostics,d=>d.Code=="NGR0407" && d.IsError);
            Assert.DoesNotContain((await session.AnalyzeAsync(bad with {Text="good",Version=3},inputs,default)).Diagnostics,d=>d.IsError);
        }
        finally { root.Delete(true); }
    }
    [Fact] public void Fixing_provider_error_includes_previous_unclassified_target()
    {
        var root=Directory.CreateTempSubdirectory("nitrogen-cross-file-");
        try
        {
            File.WriteAllText(Path.Combine(root.FullName,"Check.ngr"),"syntax module Check { token Word = ['a'..'z']+; syntax Document = Value:Word; }");
            File.WriteAllText(Path.Combine(root.FullName,"Helper.cs"),"""
                using Nitrogen.Workspace;
                public static class Helper {
                  public static DocumentDiagnosticProvider Diagnostics { get; } = new(c =>
                    c.Document.Text == "bad" ? [new AnalysisIssue("CHECK1", "bad input",
                      new(System.IO.Path.Combine(c.Inputs.Root,"notes.txt"),0,1),[],"test",true)] : []);
                }
                """);
            File.WriteAllText(Path.Combine(root.FullName,"nitrogen.json"),JsonSerializer.Serialize(new { languages=new[] { new { name="Check",extensions=new[]{".check"},grammars=new[]{"Check.ngr"},start="Check.Document",sources=new[]{"Helper.cs"} } } }));
            string path=Path.Combine(root.FullName,"input.check"), target=Path.Combine(root.FullName,"notes.txt");
            File.WriteAllText(path,"good"); File.WriteAllText(target,"note");
            string uri=new Uri(path).AbsoluteUri,targetUri=new Uri(target).AbsoluteUri;
            using var service=new NitrogenLanguageService(new LanguageRegistry());
            service.ConfigureWorkspace(root.FullName); service.IndexWorkspace(root.FullName);service.Open(uri,1,"good");
            Assert.Contains(targetUri,service.Change(uri,2,"bad"));
            Assert.Contains(service.Diagnostics(targetUri),d=>d.Code=="CHECK1");
            Assert.Contains(targetUri,service.Change(uri,3,"good"));
            Assert.DoesNotContain(service.Diagnostics(targetUri),d=>d.Code=="CHECK1");
        }
        finally { root.Delete(true); }
    }
    [Fact] public void Snapshot_disposal_releases_provider_references()
    {
        var workspace=new GrammarWorkspace();workspace.SetGrammar("Check.ngr","syntax module Check { syntax Document = \"ok\"; }");
        workspace.Sources["Helper.cs"]="using Nitrogen.Workspace; public static class Helper { public static DocumentDiagnosticProvider Diagnostics {get;} = new(c=>[]); }";
        var snapshot=workspace.Compile();Assert.True(snapshot.Succeeded,string.Join("\n",snapshot.Diagnostics));Assert.Single(snapshot.DiagnosticProviders);
        snapshot.Dispose();Assert.Empty(snapshot.DiagnosticProviders);
    }
}
