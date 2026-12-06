using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Snow.Analyzers;

namespace Snow.Analyzers.Tests;

public class NoCommentsAnalyzerTests
{
    private const string Root = "/repo";
    private const string SourcePath = Root + "/src/Thing.cs";

    private const string Commented = """
        namespace N;

        /// <summary>Doc.</summary>
        public class C
        {
            // Line.
            public int X; // Trailing.
            /* Block. */
            public string Url = "https://example.com // not a comment";
        }
        """;

    private const string Clean = """
        namespace N;

        public class C
        {
            public string Url = "https://example.com // not a comment";
        }
        """;

    [Fact]
    public async Task Every_comment_is_reported_without_a_baseline()
    {
        var diagnostics = await AnalyzeAsync(Commented);

        Assert.Equal(4, diagnostics.Count(d => d.Id == "SNOW0001"));
    }

    [Fact]
    public async Task Strings_that_look_like_comments_are_not_reported()
    {
        Assert.Empty(await AnalyzeAsync(Clean));
    }

    [Fact]
    public async Task A_file_within_its_baseline_is_not_reported()
    {
        Assert.Empty(await AnalyzeAsync(Commented, baseline: "src/Thing.cs\t4\n"));
    }

    [Fact]
    public async Task A_file_over_its_baseline_reports_every_comment()
    {
        var diagnostics = await AnalyzeAsync(Commented, baseline: "src/Thing.cs\t3\n");

        Assert.Equal(4, diagnostics.Count(d => d.Id == "SNOW0001"));
        Assert.Contains("src/Thing.cs has 4", diagnostics[0].GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_baseline_above_the_count_asks_to_be_lowered()
    {
        var diagnostics = await AnalyzeAsync(Commented, baseline: "src/Thing.cs\t6\n");

        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal("SNOW0002", diagnostic.Id);
        Assert.Contains("lower it to 4", diagnostic.GetMessage(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Markup_comments_count_against_their_file()
    {
        var markup = new FakeText(Root + "/src/View.axaml", "<UserControl>\n  <!-- One -->\n  <!-- Two -->\n</UserControl>\n");

        var diagnostics = await AnalyzeAsync(Clean, baseline: "src/View.axaml\t1\n", markup);

        Assert.Equal(2, diagnostics.Count(d => d.Id == "SNOW0001"));
    }

    private static async Task<ImmutableArray<Diagnostic>> AnalyzeAsync(string source, string? baseline = null, params AdditionalText[] extra)
    {
        var tree = CSharpSyntaxTree.ParseText(source, path: SourcePath);
        var compilation = CSharpCompilation.Create(
            "Test",
            [tree],
            [MetadataReference.CreateFromFile(typeof(object).Assembly.Location)],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        var files = extra.ToList();
        if (baseline is not null) files.Add(new FakeText(Root + "/" + NoCommentsAnalyzer.BaselineFileName, baseline));
        var options = new AnalyzerOptions([.. files]);
        var analyzers = compilation.WithAnalyzers([new NoCommentsAnalyzer()], options);
        return await analyzers.GetAnalyzerDiagnosticsAsync();
    }

    private sealed class FakeText(string path, string text) : AdditionalText
    {
        public override string Path { get; } = path;

        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(text);
    }
}
