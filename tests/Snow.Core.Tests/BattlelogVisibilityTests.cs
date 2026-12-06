using System.Text.Json;
using Snow.Core.Battlelog;
using Xunit;

namespace Snow.Core.Tests;

public class BattlelogVisibilityTests
{
    private const string Form = """
        <form id="profile-edit-form" method="POST" action="/bf3/user/setStatusmessage/"><input type="text" name="message" value="x" /></form>
        <form id="profile-edit-full-form" class="base-do-ajax" action="/bf3/profile/update/" method="post">
         <input type="hidden" name="post-check-sum" value="old" />
         <input type="text" name="profile-edit-gravatar" id="profile-edit-gravatar" value="" style="display:none;" />
         <input type="hidden" value="111" name="profile-edit-personaId[]" />
         <input maxlength="4" type="text" value="T&amp;G" name="profile-edit-clantag[111_cem_ea_id_2]" />
         <textarea id="profile-edit-presentation" name="profile-edit-presentation">
        Hi &lt;there&gt;
        second</textarea>
         <select id="profile-edit-location" name="profile-edit-location"><option value="" >None</option><option value="DE" SELECTED>Germany</option></select>
         <select name="profile-edit-ampm"><option value="24" >24</option><option value="12" >12</option></select>
         <input type="checkbox" value="0" class="profile-edit-checkbox" id="profile-edit-invisiblemode" name="profile-edit-invisiblemode" checked >
         <input value="1" type="checkbox" class="profile-edit-checkbox" name="profile-edit-focusgame" id="profile-edit-launchgameready" />
         <input type="checkbox" checked="yes" name="profile-edit-originlaunch" value="2" />
         <input type="checkbox" checked="yes" name="mutedSounds[]" value="1" />
         <input type="checkbox" name="mutedSounds[]" value="2" />
         <input type="checkbox" checked="yes" name="mutedSounds[]" value="4" />
         <input id="profile-edit-full-form-submit" type="submit" value="Save" />
        </form>
        """;

    private static Dictionary<string, List<string>> Pairs(string body) => body.Split('&')
        .Select(p => p.Split('=', 2))
        .GroupBy(p => Uri.UnescapeDataString(p[0]), p => Uri.UnescapeDataString(p[1]))
        .ToDictionary(g => g.Key, g => g.ToList());

    [Fact]
    public void TheFormIsReadTheWayABrowserWouldSendIt()
    {
        var form = ProfileForm.Parse(Form)!;
        Assert.Equal("/bf3/profile/update/", form.Action);
        Assert.True(form.Visible);
        var fields = form.Fields.ToDictionary(f => f.Key, f => f.Value);
        Assert.Equal("T&G", fields["profile-edit-clantag[111_cem_ea_id_2]"]);
        Assert.Equal("Hi <there>\r\nsecond", fields["profile-edit-presentation"]);
        Assert.Equal("DE", fields["profile-edit-location"]);
        Assert.Equal("24", fields["profile-edit-ampm"]);
        Assert.Equal("2", fields["profile-edit-originlaunch"]);
        Assert.False(fields.ContainsKey("profile-edit-focusgame"));
        Assert.False(fields.ContainsKey("message"));
        Assert.Equal(["1", "2", "4"], form.Sounds);
        Assert.Equal(["1", "4"], form.SoundsOn);
    }

    [Fact]
    public void TurningPresenceOffSendsEverythingElseUnchanged()
    {
        var pairs = Pairs(ProfileForm.Parse(Form)!.Body(visible: false, "new"));
        Assert.Equal(["new"], pairs["post-check-sum"]);
        Assert.False(pairs.ContainsKey("profile-edit-invisiblemode"));
        Assert.Equal(["DE"], pairs["profile-edit-location"]);
        Assert.Equal(["T&G"], pairs["profile-edit-clantag[111_cem_ea_id_2]"]);
        Assert.Equal(["2"], pairs["mutedSounds[]"]);
        Assert.Equal(["0"], Pairs(ProfileForm.Parse(Form)!.Body(visible: true, "new"))["profile-edit-invisiblemode"]);
    }

    [Fact]
    public void WithEverySoundOffAllAreSentAsMuted()
    {
        var form = ProfileForm.Parse(Form.Replace("checked=\"yes\" name=\"mutedSounds[]\"", "name=\"mutedSounds[]\"", StringComparison.Ordinal))!;
        Assert.Equal(["1", "2", "4"], Pairs(form.Body(visible: true, "c"))["mutedSounds[]"]);
    }

    [Fact]
    public void AFormWithPresenceOffIsNotVisibleAndOnlyRealChangesCount()
    {
        var before = ProfileForm.Parse(Form)!;
        var after = ProfileForm.Parse(Form.Replace("id=\"profile-edit-invisiblemode\" name=\"profile-edit-invisiblemode\" checked", "name=\"profile-edit-invisiblemode\"", StringComparison.Ordinal))!;
        Assert.False(after.Visible);
        Assert.Empty(before.Differences(after));
        var moved = ProfileForm.Parse(Form.Replace("<option value=\"DE\" SELECTED>", "<option value=\"DE\" >", StringComparison.Ordinal))!;
        Assert.Equal(["profile-edit-location"], before.Differences(moved));
    }

    [Fact]
    public void APageWithoutTheFormIsNull() => Assert.Null(ProfileForm.Parse("<html><form id=\"other\"></form></html>"));

    [Fact]
    public void PushCredentialsComeFromThePagesGlobalContext()
    {
        const string json = """{"template":"x","globalContext":{"pushOperator":"planet","pushConnections":[{"sslWsAddress":"beaconpush.battlelog.com","apiKey":"planet","channels":["bp:user"],"token":"1;abc","user":"42"}]},"context":{}}""";
        Assert.Equal(new BeaconPush.Credentials("beaconpush.battlelog.com", "planet", "42", "1;abc"), BeaconPush.ReadCredentials(json));
        Assert.Null(BeaconPush.ReadCredentials("""{"globalContext":{"pushConnections":[]}}"""));
    }

    [Fact]
    public void SockJsFramesWrapEachMessageAsAJsonString()
    {
        Assert.Equal('o', BeaconPush.Decode("o")!.Kind);
        Assert.Equal('h', BeaconPush.Decode("h")!.Kind);
        var frame = BeaconPush.Decode("a[\"[\\\"subscriptions-changed\\\",{\\\"subscriptions\\\":[\\\"web\\\"]}]\"]")!;
        Assert.Equal("subscriptions-changed", frame.Messages[0].Type);
        Assert.Equal("web", frame.Messages[0].Data.GetProperty("subscriptions")[0].GetString());
        Assert.Equal("3000 Go away!", BeaconPush.Decode("c[3000,\"Go away!\"]")!.CloseReason);

        var sent = JsonSerializer.Deserialize<string[]>(BeaconPush.Encode("set-subscriptions-request", new { subscriptions = new[] { "web" } }))!;
        Assert.Equal("""["set-subscriptions-request",{"subscriptions":["web"]}]""", sent[0]);
    }
}
