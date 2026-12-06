using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Snow.Core.Battlelog;

public sealed partial class ProfileForm
{
    public const string FormId = "profile-edit-full-form";
    public const string PresenceField = "profile-edit-invisiblemode";
    private const string SoundField = "mutedSounds[]";

    private ProfileForm(string action, List<KeyValuePair<string, string>> fields, List<string> sounds, List<string> soundsOn)
    {
        Action = action;
        Fields = fields;
        Sounds = sounds;
        SoundsOn = soundsOn;
    }

    public string Action { get; }

    public IReadOnlyList<KeyValuePair<string, string>> Fields { get; }

    public IReadOnlyList<string> Sounds { get; }

    public IReadOnlyList<string> SoundsOn { get; }

    public bool Visible => Fields.Any(f => f.Key == PresenceField);

    public static ProfileForm? Parse(string html)
    {
        var start = html.IndexOf($"<form id=\"{FormId}\"", StringComparison.Ordinal);
        if (start < 0) return null;
        var end = html.IndexOf("</form>", start, StringComparison.Ordinal);
        if (end < 0) return null;
        var form = html[start..end];
        var action = Attr(form[..form.IndexOf('>', StringComparison.Ordinal)], "action");
        if (string.IsNullOrEmpty(action)) return null;

        var fields = new List<KeyValuePair<string, string>>();
        var sounds = new List<string>();
        var soundsOn = new List<string>();
        foreach (Match m in Control().Matches(form))
        {
            var tag = m.Groups["tag"].Value;
            if (Attr(tag, "name") is not { Length: > 0 } name || HasFlag(tag, "disabled")) continue;
            switch (m.Groups["kind"].Value.ToLowerInvariant())
            {
                case "input":
                    var type = (Attr(tag, "type") ?? "text").ToLowerInvariant();
                    if (type is "submit" or "button" or "reset" or "image" or "file") continue;
                    var value = Attr(tag, "value") ?? (type is "checkbox" or "radio" ? "on" : "");
                    var on = HasFlag(tag, "checked");
                    if (name == SoundField)
                    {
                        sounds.Add(value);
                        if (on) soundsOn.Add(value);
                        continue;
                    }
                    if (type is "checkbox" or "radio" && !on) continue;
                    fields.Add(new(name, value));
                    break;
                case "textarea":
                    var text = WebUtility.HtmlDecode(m.Groups["body"].Value);
                    if (text.StartsWith("\r\n", StringComparison.Ordinal)) text = text[2..];
                    else if (text.StartsWith('\n')) text = text[1..];
                    fields.Add(new(name, text.Replace("\r\n", "\n").Replace("\n", "\r\n")));
                    break;
                case "select":
                    var options = Option().Matches(m.Groups["body"].Value).Select(o => o.Groups["tag"].Value).ToList();
                    var chosen = options.FirstOrDefault(o => HasFlag(o, "selected")) ?? options.FirstOrDefault();
                    if (chosen is not null) fields.Add(new(name, Attr(chosen, "value") ?? ""));
                    break;
            }
        }
        return new ProfileForm(WebUtility.HtmlDecode(action), fields, sounds, soundsOn);
    }

    public string Body(bool visible, string postChecksum)
    {
        var pairs = Fields.Where(f => f.Key is not (PresenceField or "post-check-sum")).ToList();
        pairs.Insert(0, new("post-check-sum", postChecksum));
        if (visible) pairs.Add(new(PresenceField, "0"));
        var muted = SoundsOn.Count == 0 ? Sounds : Sounds.Where(s => !SoundsOn.Contains(s));
        pairs.AddRange(muted.Select(s => new KeyValuePair<string, string>(SoundField, s)));
        var body = new StringBuilder();
        foreach (var (key, value) in pairs)
        {
            if (body.Length > 0) body.Append('&');
            body.Append(Uri.EscapeDataString(key)).Append('=').Append(Uri.EscapeDataString(value));
        }
        return body.ToString();
    }

    public IEnumerable<string> Differences(ProfileForm other)
    {
        static Dictionary<string, string> Map(ProfileForm f) => f.Fields
            .Where(p => p.Key is not (PresenceField or "post-check-sum"))
            .GroupBy(p => p.Key).ToDictionary(g => g.Key, g => string.Join("\n", g.Select(p => p.Value)));
        var mine = Map(this);
        var theirs = Map(other);
        foreach (var key in mine.Keys.Union(theirs.Keys).Order(StringComparer.Ordinal))
            if (!mine.TryGetValue(key, out var a) || !theirs.TryGetValue(key, out var b) || a != b) yield return key;
        if (!SoundsOn.Order().SequenceEqual(other.SoundsOn.Order())) yield return SoundField;
    }

    private static string? Attr(string tag, string name)
    {
        var m = Regex.Match(tag, $@"\s{Regex.Escape(name)}\s*=\s*(?:""(?<v>[^""]*)""|'(?<v>[^']*)'|(?<v>[^\s>]+))", RegexOptions.IgnoreCase);
        return m.Success ? WebUtility.HtmlDecode(m.Groups["v"].Value) : null;
    }

    private static bool HasFlag(string tag, string name) =>
        Regex.IsMatch(tag, $@"\s{Regex.Escape(name)}(?=[\s=/>])", RegexOptions.IgnoreCase);

    [GeneratedRegex(@"(?<tag><(?<kind>input|select|textarea)\b[^>]*>)(?:(?<=<select\b[^>]*>)(?<body>.*?)</select>|(?<=<textarea\b[^>]*>)(?<body>.*?)</textarea>)?",
        RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex Control();

    [GeneratedRegex(@"(?<tag><option\b[^>]*>)", RegexOptions.IgnoreCase)]
    private static partial Regex Option();
}
