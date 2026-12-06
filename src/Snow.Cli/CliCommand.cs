using Microsoft.Extensions.DependencyInjection;

namespace Snow.Cli;

internal sealed record CliContext(IServiceProvider Services, string[] Args)
{
    public T Get<T>() where T : notnull => Services.GetRequiredService<T>();
}

internal readonly record struct HelpLine(string Usage, string Text);

internal sealed record CliCommand(string Name, Func<CliContext, Task<int>> RunAsync)
{
    public IReadOnlyList<string> Aliases { get; init; } = [];

    public Func<string[], bool>? When { get; init; }

    public string? Section { get; init; }

    public string? AliasOf { get; init; }

    public IReadOnlyList<HelpLine> Usage { get; init; } = [];

    public IReadOnlyList<HelpLine> Options { get; init; } = [];

    public bool PassThrough { get; init; }

    public string Group => (AliasOf ?? Name).Split(' ')[0];

    public bool Listed => Section is not null && AliasOf is null;

    public IEnumerable<string> Names => Aliases.Prepend(Name);

    public int Matches(string[] args)
    {
        if (When is not null && !When(args)) return 0;
        foreach (var name in Names)
        {
            var words = name.Split(' ');
            if (args.Length >= words.Length && words.Select((w, i) => string.Equals(w, args[i], StringComparison.OrdinalIgnoreCase)).All(same => same))
                return words.Length;
        }
        return 0;
    }
}
