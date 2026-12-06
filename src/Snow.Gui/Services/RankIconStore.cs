using Avalonia.Media.Imaging;
using Snow.Gui.ViewModels;

namespace Snow.Gui.Services;

public sealed class RankIconStore : IDisposable
{
    private const string Bf4Cdn = "https://cdn.battlelog.com/bl-cdn/cdnprefix/develop-20260605/public/profile/warsaw/gamedata/rank/smallns";
    private const string Bf3Cdn = "https://d34ymitoc1pg7m.cloudfront.net/bf3/ranks/64x64";

    private static readonly Dictionary<string, string> Bf3Hashes = new()
    {
        ["r0"] = "0261160d",
        ["r1"] = "03a4f3a8",
        ["r2"] = "82ac8fb8",
        ["r3"] = "368049ef",
        ["r4"] = "77bbce87",
        ["r5"] = "9fbc6461",
        ["r6"] = "add780fb",
        ["r7"] = "3de00b70",
        ["r8"] = "55080b00",
        ["r9"] = "69e70ac8",
        ["r10"] = "315cfa80",
        ["r11"] = "8ffdf1d3",
        ["r12"] = "cd1fc1ae",
        ["r13"] = "c297248e",
        ["r14"] = "c4da8ecc",
        ["r15"] = "703b2037",
        ["r16"] = "cf33372b",
        ["r17"] = "5a237d47",
        ["r18"] = "cce0233d",
        ["r19"] = "75aa71c5",
        ["r20"] = "bd1912a2",
        ["r21"] = "11e024c5",
        ["r22"] = "dda9c29f",
        ["r23"] = "5e744d99",
        ["r24"] = "20637f33",
        ["r25"] = "6361a853",
        ["r26"] = "3a55a266",
        ["r27"] = "af7fdd9a",
        ["r28"] = "3e36c597",
        ["r29"] = "424ca648",
        ["r30"] = "eacb2312",
        ["r31"] = "b61e46e2",
        ["r32"] = "a6e463fb",
        ["r33"] = "de2e35ed",
        ["r34"] = "a8973be4",
        ["r35"] = "d9d9caa2",
        ["r36"] = "931ad6bb",
        ["r37"] = "0b8f8350",
        ["r38"] = "d3722973",
        ["r39"] = "1ddaad70",
        ["r40"] = "d2dd4dda",
        ["r41"] = "ba31b43d",
        ["r42"] = "736935f3",
        ["r43"] = "bb15b62a",
        ["r44"] = "1520650c",
        ["r45"] = "704318ee",
        ["ss1"] = "3760971b",
        ["ss2"] = "7391de35",
        ["ss3"] = "cc05af0a",
        ["ss4"] = "67885ef6",
        ["ss5"] = "7f25a706",
        ["ss6"] = "cb299975",
        ["ss7"] = "642930eb",
        ["ss8"] = "7d217394",
        ["ss9"] = "fb6d27fc",
        ["ss10"] = "19e24829",
        ["ss11"] = "6c05ab48",
        ["ss12"] = "4e724054",
        ["ss13"] = "a9fb41a1",
        ["ss14"] = "7de1f8fe",
        ["ss15"] = "436ade77",
        ["ss16"] = "e29c6890",
        ["ss17"] = "91f798cc",
        ["ss18"] = "f8939a75",
        ["ss19"] = "3ed3d738",
        ["ss20"] = "558e008d",
        ["ss21"] = "c35e09eb",
        ["ss22"] = "0264515c",
        ["ss23"] = "71c63ce9",
        ["ss24"] = "602adb0c",
        ["ss25"] = "84ba53c5",
        ["ss26"] = "76f6a489",
        ["ss27"] = "ebb8cefa",
        ["ss28"] = "290b51ef",
        ["ss29"] = "a86e61f9",
        ["ss30"] = "70db5d27",
        ["ss31"] = "84a199ef",
        ["ss32"] = "280f76ca",
        ["ss33"] = "58c096ef",
        ["ss34"] = "302ea03c",
        ["ss35"] = "a69763a1",
        ["ss36"] = "e28eb2f1",
        ["ss37"] = "03dc0084",
        ["ss38"] = "68f547d2",
        ["ss39"] = "2262faa3",
        ["ss40"] = "8fe51364",
        ["ss41"] = "ee1ff4ed",
        ["ss42"] = "0d640ba3",
        ["ss43"] = "e7ec7ee3",
        ["ss44"] = "57492b78",
        ["ss45"] = "b3bd6453",
        ["ss46"] = "9477b8e7",
        ["ss47"] = "2a73b5c9",
        ["ss48"] = "7fd01d7c",
        ["ss49"] = "e87c8cac",
        ["ss50"] = "86a0c4ba",
        ["ss51"] = "620da3cc",
        ["ss52"] = "01b73736",
        ["ss53"] = "dabd79e5",
        ["ss54"] = "2487451a",
        ["ss55"] = "9d2abf2d",
        ["ss56"] = "fd463b13",
        ["ss57"] = "3294a763",
        ["ss58"] = "ae09b126",
        ["ss59"] = "25f8fdb3",
        ["ss60"] = "f62ea903",
        ["ss61"] = "1ebf6a14",
        ["ss62"] = "da488e33",
        ["ss63"] = "2658799e",
        ["ss64"] = "b560c0cb",
        ["ss65"] = "9988db98",
        ["ss66"] = "3d48f049",
        ["ss67"] = "6461e5a0",
        ["ss68"] = "453cc5f0",
        ["ss69"] = "1f4078ef",
        ["ss70"] = "faaaacaa",
        ["ss71"] = "4961077b",
        ["ss72"] = "c772d77a",
        ["ss73"] = "34a0b9db",
        ["ss74"] = "c167f78f",
        ["ss75"] = "9ef80f1c",
        ["ss76"] = "3acbc8d1",
        ["ss77"] = "12b02ed3",
        ["ss78"] = "c54b5b6c",
        ["ss79"] = "0b19eae8",
        ["ss80"] = "099a42e2",
        ["ss81"] = "e422d3e6",
        ["ss82"] = "7c74ff0f",
        ["ss83"] = "69494ad9",
        ["ss84"] = "fbedf89c",
        ["ss85"] = "05b5fdb8",
        ["ss86"] = "435f1adc",
        ["ss87"] = "e0ed546a",
        ["ss88"] = "01cfb78e",
        ["ss89"] = "9a2769ba",
        ["ss90"] = "379c077c",
        ["ss91"] = "7d0c8e74",
        ["ss92"] = "74b4751d",
        ["ss93"] = "12f9f9e1",
        ["ss94"] = "b98882bf",
        ["ss95"] = "8dff863f",
        ["ss96"] = "2db0fade",
        ["ss97"] = "932e26be",
        ["ss98"] = "dc18ed66",
        ["ss99"] = "637011d4",
        ["ss100"] = "bc01ddd0",
    };

    private readonly ImageCache _cache = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Snow", "ranks"), ".png");
    private readonly Dictionary<string, RankView> _views = new();

    public static string? Url(string game, int rank)
    {
        if (rank < 0) return null;
        switch (game)
        {
            case "bf4":
                return rank <= 140 ? $"{Bf4Cdn}/r{rank}.png" : null;
            case "bf3":
                var name = rank < 46 ? $"r{rank}" : rank <= 145 ? $"ss{rank - 45}" : "ss100";
                return Bf3Hashes.TryGetValue(name, out var hash) ? $"{Bf3Cdn}/{name}-{hash}.png" : null;
            default:
                return null;
        }
    }

    public RankView? Get(string game, int rank)
    {
        if (Url(game, rank) is not { } url) return null;
        var key = $"{game}-{rank}";
        if (_views.TryGetValue(key, out var known)) return known;
        var view = new RankView(rank);
        _views[key] = view;
        UiTask.Run(LoadAsync(view, key, url));
        return view;
    }

    private async Task LoadAsync(RankView view, string key, string url)
    {
        try
        {
            var result = await _cache.GetAsync(key, () => _cache.FetchAsync(url));
            if (result.Outcome == FetchOutcome.Failed) _views.Remove(key);
            if (result.Bytes is not { } bytes) return;
            using var stream = new MemoryStream(bytes);
            view.Image = new Bitmap(stream);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException) { }
    }

    public void Dispose() => _cache.Dispose();
}
