using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace Snow.Analyzers;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class NoCommentsAnalyzer : DiagnosticAnalyzer
{
    public const string BaselineFileName = "comments.baseline";

    public static readonly DiagnosticDescriptor CommentNotAllowed = new(
        "SNOW0001",
        "Comments are not allowed",
        "Comments are not allowed: name it in code, or record the decision in docs/adr ({0} has {1}, {2} allows {3})",
        "Style",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public static readonly DiagnosticDescriptor BaselineTooHigh = new(
        "SNOW0002",
        "Comment baseline is higher than needed",
        "{0} has {1} comments but {2} allows {3}: lower it to {1} (tools/comment-ratchet.sh does it)",
        "Style",
        DiagnosticSeverity.Warning,
        isEnabledByDefault: true);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => ImmutableArray.Create(CommentNotAllowed, BaselineTooHigh);

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterCompilationStartAction(start =>
        {
            var baseline = Baseline.From(start.Options.AdditionalFiles, start.CancellationToken);
            start.RegisterSyntaxTreeAction(tree => AnalyzeTree(tree, baseline));
            start.RegisterCompilationEndAction(end => AnalyzeMarkup(end, baseline));
        });
    }

    private static void AnalyzeTree(SyntaxTreeAnalysisContext context, Baseline baseline)
    {
        var comments = context.Tree.GetRoot(context.CancellationToken)
            .DescendantTrivia(descendIntoTrivia: true)
            .Where(IsComment)
            .Select(t => t.GetLocation())
            .ToList();
        Report(context.Tree.FilePath, comments, Location.Create(context.Tree, new TextSpan(0, 0)), baseline, context.ReportDiagnostic);
    }

    private static void AnalyzeMarkup(CompilationAnalysisContext context, Baseline baseline)
    {
        foreach (var file in context.Options.AdditionalFiles.Where(f => f.Path.EndsWith(".axaml", StringComparison.OrdinalIgnoreCase)))
        {
            var text = file.GetText(context.CancellationToken);
            if (text is null) continue;
            var content = text.ToString();
            var comments = new List<Location>();
            for (var at = content.IndexOf("<!--", StringComparison.Ordinal); at >= 0; at = content.IndexOf("<!--", at + 4, StringComparison.Ordinal))
            {
                var span = new TextSpan(at, 4);
                comments.Add(Location.Create(file.Path, span, text.Lines.GetLinePositionSpan(span)));
            }
            Report(file.Path, comments, Location.Create(file.Path, default, default), baseline, context.ReportDiagnostic);
        }
    }

    private static void Report(string path, List<Location> comments, Location fileStart, Baseline baseline, Action<Diagnostic> report)
    {
        var name = baseline.RelativePath(path);
        var allowed = baseline.AllowedFor(name);
        if (comments.Count > allowed)
        {
            foreach (var comment in comments)
                report(Diagnostic.Create(CommentNotAllowed, comment, name, comments.Count, BaselineFileName, allowed));
        }
        else if (comments.Count < allowed)
        {
            report(Diagnostic.Create(BaselineTooHigh, fileStart, name, comments.Count, BaselineFileName, allowed));
        }
    }

    private static bool IsComment(SyntaxTrivia trivia) =>
        trivia.IsKind(SyntaxKind.SingleLineCommentTrivia)
        || trivia.IsKind(SyntaxKind.MultiLineCommentTrivia)
        || trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia)
        || trivia.IsKind(SyntaxKind.MultiLineDocumentationCommentTrivia);

    private sealed class Baseline
    {
        private readonly string? _root;
        private readonly Dictionary<string, int> _allowed;

        private Baseline(string? root, Dictionary<string, int> allowed)
        {
            _root = root;
            _allowed = allowed;
        }

        public static Baseline From(ImmutableArray<AdditionalText> files, CancellationToken cancellationToken)
        {
            var allowed = new Dictionary<string, int>(StringComparer.Ordinal);
            var file = files.FirstOrDefault(f => string.Equals(Path.GetFileName(f.Path), BaselineFileName, StringComparison.OrdinalIgnoreCase));
            if (file?.GetText(cancellationToken) is not { } text) return new Baseline(null, allowed);
            foreach (var line in text.Lines)
            {
                var parts = line.ToString().Split('\t');
                if (parts.Length == 2 && int.TryParse(parts[1].Trim(), out var count))
                    allowed[parts[0].Trim()] = count;
            }
            return new Baseline(Path.GetDirectoryName(file.Path), allowed);
        }

        public int AllowedFor(string relativePath) => _allowed.TryGetValue(relativePath, out var count) ? count : 0;

        public string RelativePath(string path)
        {
            var full = path.Replace('\\', '/');
            if (_root is null) return full;
            var root = _root.Replace('\\', '/').TrimEnd('/') + "/";
            return full.StartsWith(root, StringComparison.OrdinalIgnoreCase) ? full.Substring(root.Length) : full;
        }
    }
}
