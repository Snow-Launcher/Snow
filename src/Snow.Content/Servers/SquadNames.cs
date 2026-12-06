namespace Snow.Content.Servers;

public static class SquadNames
{
    private static readonly string[] Names =
    [
        "Alpha", "Bravo", "Charlie", "Delta", "Echo", "Foxtrot", "Golf", "Hotel", "India", "Juliet", "Kilo", "Lima", "Mike",
        "November", "Oscar", "Papa", "Quebec", "Romeo", "Sierra", "Tango", "Uniform", "Victor", "Whiskey", "X-ray", "Yankee", "Zulu",
    ];

    public static string? Of(int squad) => squad switch
    {
        <= 0 => null,
        <= 26 => Names[squad - 1],
        _ => squad.ToString(CultureInfo.InvariantCulture),
    };
}
