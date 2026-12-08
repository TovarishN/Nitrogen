namespace Nitrogen.Workspace;

/// <summary>One analysis request. Inputs include every supplied overlay and the current document; validators must use these texts.</summary>
public sealed record DocumentDiagnosticContext(DocumentInput Document, InputSnapshot Inputs, LanguageDefinition Definition);
/// <summary>A helper-exported, snapshot-scoped validation extension. Owned by its compiled workspace snapshot.</summary>
public sealed class DocumentDiagnosticProvider(Func<DocumentDiagnosticContext,IReadOnlyList<AnalysisIssue>> analyze)
{
    public IReadOnlyList<AnalysisIssue> Analyze(DocumentDiagnosticContext context) => analyze(context);
}
