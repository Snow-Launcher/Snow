using System.Text.Json;
using Snow.Content.Library;

namespace Snow.Core.Tests;

public class OwnedGamesPagingTests
{
    private static JsonElement Page(string next, string items) =>
        JsonDocument.Parse("""{"me":{"ownedGameProducts":{"next":""" + next + ""","totalCount":80,"items":[""" + items + "]}}}").RootElement;

    private const string Bf4 = """{"originOfferId":"OFB-EAST:109552154","product":{"name":"Battlefield 4","gameSlug":"battlefield-4","downloadable":true}}""";

    [Fact]
    public void A_page_with_a_next_cursor_asks_for_more()
    {
        var (items, next) = EntitlementService.ReadPage(Page("\"200\"", Bf4));

        Assert.Equal("Battlefield 4", Assert.Single(items).Name);
        Assert.Equal("200", next);
    }

    [Fact]
    public void An_empty_page_can_still_point_further()
    {
        var (items, next) = EntitlementService.ReadPage(Page("\"10\"", ""));

        Assert.Empty(items);
        Assert.Equal("10", next);
    }

    [Fact]
    public void The_last_page_has_no_next_cursor()
    {
        var (_, next) = EntitlementService.ReadPage(Page("null", Bf4));

        Assert.Null(next);
    }
}
