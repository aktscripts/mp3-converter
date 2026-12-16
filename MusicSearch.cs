using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Mp3Converter;

internal static class MusicSearch
{
    // Public YouTube Music song search. The normal YouTube search remains
    // available if the public player's response format changes.
    public static async Task<List<JsonNode>> Songs(Track track, CancellationToken token)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(6));
        var body = new
        {
            context = new { client = new {
                clientName = "WEB_REMIX", clientVersion = $"1.{DateTime.UtcNow:yyyyMMdd}.01.00", hl = "en"
            }},
            query = $"{track.Artist.Split(',')[0].Trim()} {track.Title}",
            @params = "EgWKAQIIAWoKEAkQBRAKEAMQBA%3D%3D"
        };
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "https://music.youtube.com/youtubei/v1/search?prettyPrint=false");
            request.Headers.Add("Origin", "https://music.youtube.com");
            request.Headers.Referrer = new Uri("https://music.youtube.com/");
            request.Content = JsonContent.Create(body);
            using var response = await Sources.Client.SendAsync(request, limit.Token);
            if (!response.IsSuccessStatusCode) return [];
            var root = await response.Content.ReadFromJsonAsync<JsonNode>(cancellationToken: limit.Token);
            return Parse(root);
        }
        catch (Exception e) when (!token.IsCancellationRequested &&
            e is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException)
        {
            return [];
        }
    }

    static IEnumerable<JsonNode> Items(JsonNode? array) =>
        array is JsonArray items ? items.OfType<JsonObject>() : [];

    internal static List<JsonNode> Parse(JsonNode? root)
    {
        List<JsonNode> results = [];
        var tabs = root?["contents"]?["tabbedSearchResultsRenderer"]?["tabs"];
        foreach (var tab in Items(tabs))
        foreach (var shelf in Items(tab["tabRenderer"]?["content"]?["sectionListRenderer"]?["contents"]))
        foreach (var row in Items(shelf["musicShelfRenderer"]?["contents"]))
        {
            var song = row["musicResponsiveListItemRenderer"];
            var columns = Items(song?["flexColumns"]).Select(c =>
                Items(c["musicResponsiveListItemFlexColumnRenderer"]?["text"]?["runs"])).ToList();
            if (columns.Count < 2) continue;
            var first = columns[0].FirstOrDefault();
            var id = first?["navigationEndpoint"]?["watchEndpoint"].Field("videoId") ?? "";
            if (id.Length == 0 || song?["musicItemRendererDisplayPolicy"]?.ToString().Contains("GREY_OUT") == true) continue;
            List<string> artists = [];
            string album = "";
            int duration = 0;
            foreach (var run in columns[1])
            {
                var browse = run["navigationEndpoint"]?["browseEndpoint"];
                var type = browse?["browseEndpointContextSupportedConfigs"]?["browseEndpointContextMusicConfig"].Field("pageType");
                var text = run.Field("text");
                if (type == "MUSIC_PAGE_TYPE_ARTIST") artists.Add(text);
                else if (type == "MUSIC_PAGE_TYPE_ALBUM") album = text;
                else if (text.Contains(':'))
                {
                    var parts = text.Split(':');
                    if (parts.Length is 2 or 3 && parts.All(p => int.TryParse(p, out int n) && n is >= 0 and < 1000))
                        duration = parts.Aggregate(0, (total, part) => total * 60 + int.Parse(part));
                }
            }
            if (duration <= 0) continue;
            results.Add(new JsonObject {
                ["id"] = id, ["title"] = first.Field("text"), ["channel"] = string.Join(", ", artists),
                ["album"] = album, ["duration"] = (double)duration
            });
        }
        return results;
    }
}
