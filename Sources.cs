using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Mp3Converter;

record Track(string Source, string Url, string Title, string Artist = "", double Seconds = 0,
    string Album = "", string Art = "", string Local = "", string Preview = "")
{
    public string Label => Artist == "" ? Title : $"{Artist} — {Title}";
}

static class Sources
{
    internal static readonly HttpClient Client = new() { Timeout = TimeSpan.FromSeconds(20) };
    internal static string Field(this JsonNode? n, string key) => n?[key]?.ToString() ?? "";
    static double Duration(JsonNode n) => n["duration"]?.GetValue<double>() ?? 0;
    static bool VideoId(string id) => Regex.IsMatch(id, @"^[a-zA-Z0-9_-]{11}$");
    static string Watch(string id) => "https://www.youtube.com/watch?v=" + id;
    static readonly string[] VideoHosts = ["youtube.com", "www.youtube.com", "music.youtube.com", "m.youtube.com", "youtu.be"];
    static readonly string[] SpotifyHosts = ["open.spotify.com", "play.spotify.com"];
    internal static Track Parse(string raw)
    {
        if (!Uri.TryCreate(raw, UriKind.Absolute, out var u) || u.Scheme is not ("http" or "https") || !u.IsDefaultPort || u.UserInfo.Length > 0)
            throw new Exception("Paste a full YouTube or Spotify link.");
        var parts = u.AbsolutePath.Trim('/').Split('/');
        if (SpotifyHosts.Contains(u.Host))
        {
            var match = Regex.Match(u.AbsolutePath, @"^/(?:intl-[a-zA-Z-]+/|embed/)?(track|album|playlist)/([a-zA-Z0-9]{22})/?$");
            if (match.Success) return new("Spotify", $"https://open.spotify.com/embed/{match.Groups[1]}/{match.Groups[2]}", "Reading Spotify link");
        }
        if (VideoHosts.Contains(u.Host))
        {
            var query = System.Web.HttpUtility.ParseQueryString(u.Query);
            var id = u.Host == "youtu.be" ? parts[0] : parts[0] is "shorts" or "live" or "embed" ?
                parts.ElementAtOrDefault(1) ?? "" : query["v"] ?? "";
            if (VideoId(id)) return new("YouTube", Watch(id), "YouTube video");
            if (query["list"] is string list && Regex.IsMatch(list, @"^[\w-]{8,100}$"))
                return new("YouTube", "https://www.youtube.com/playlist?list=" + list, "Reading YouTube playlist");
        }
        throw new Exception("Use a YouTube video or playlist, or a public Spotify track, album or playlist.");
    }

    public static async Task<List<Track>> Expand(Track link, CancellationToken token)
    {
        if (link.Source == "Spotify")
        {
            var html = await Client.GetStringAsync(link.Url, token);
            var data = Regex.Match(html, @"<script[^>]*id=""__NEXT_DATA__""[^>]*>(.*?)</script>", RegexOptions.Singleline);
            var entity = data.Success ? JsonNode.Parse(data.Groups[1].Value)?["props"]?["pageProps"]?["state"]?["data"]?["entity"] : null;
            if (entity is null) throw new Exception("Couldn’t read Spotify’s public player. Try a public link or paste a YouTube URL.");
            if (entity["trackList"] is JsonArray tracks)
            {
                return tracks.OfType<JsonObject>().Where(t => t.Field("uri").StartsWith("spotify:track:"))
                    .Select(t => new Track("Spotify", "https://open.spotify.com/embed/track/" + t.Field("uri").Split(':').Last(),
                        t.Field("title"), t.Field("subtitle").Replace('\u00a0', ' '), Duration(t) / 1000,
                        entity.Field("type") == "album" ? entity.Field("title") : "",
                        Preview: t["audioPreview"].Field("url"))).ToList();
            }
            var artist = string.Join(", ", entity["artists"]?.AsArray().Select(a => a.Field("name")) ?? []);
            var art = entity["visualIdentity"]?["image"]?.AsArray().OrderByDescending(i => i?["maxHeight"]?.GetValue<int>()).FirstOrDefault().Field("url") ?? "";
            return [link with { Title = entity.Field("title"), Artist = artist, Seconds = Duration(entity) / 1000,
                Art = art, Preview = entity["audioPreview"].Field("url") }];
        }
        if (link.Url.Contains("/playlist?"))
        {
            var videos = await Flat(link.Url, token);
            return videos.Where(v => VideoId(v.Field("id"))).Select(v => new Track("YouTube", Watch(v.Field("id")),
                v.Field("title"), v.Field("channel"), Duration(v))).ToList();
        }
        return [link];
    }

    static async Task<List<JsonNode>> Flat(string url, CancellationToken token)
    {
        var lines = await Media.Yt(["--flat-playlist", "--dump-json", "--playlist-end", "500", "--", url], token);
        return lines.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(s => JsonNode.Parse(s)).OfType<JsonNode>().ToList();
    }

    static string[] Words(string s) => Regex.Split(s.ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD)
        .Replace("’", "").Replace("'", ""), @"[^\p{L}\p{Nd}]+").Where(w => w.Length > 0).Distinct().ToArray();

    internal static double Score(Track track, string title, string channel, double seconds)
    {
        var target = Words(Regex.Split(track.Title, @"\s*[\(\[]feat\.", RegexOptions.IgnoreCase)[0]);
        var artist = Words(track.Artist.Split(',')[0]);
        var all = Words(title + " " + channel);
        var delta = Math.Abs(track.Seconds - seconds);
        if (track.Seconds > 0 && (seconds <= 0 || delta > Math.Max(15, track.Seconds * .08))) return -1;
        if (target.Length == 0 || target.Intersect(Words(title)).Count() < target.Length * .75 ||
            artist.Length > 0 && !artist.Intersect(all).Any()) return -1;
        string[] variants = ["live", "cover", "remix", "slowed", "sped", "karaoke", "instrumental", "nightcore"];
        if (variants.Intersect(Words(title)).Except(Words(track.Label)).Any()) return -1;
        return target.Intersect(all).Count() * 4 + artist.Intersect(all).Count() * 2 - delta * .4 +
            (channel.EndsWith(" - Topic", StringComparison.OrdinalIgnoreCase) ? 3 : 0);
    }

    internal record MatchPlan(string[] Videos, Uri? Preview = null);

    // Alternate credits are plausible only when the title and duration also agree.
    // These candidates must pass a separate preview comparison before conversion.
    internal static string[] Alternatives(Track track, IEnumerable<JsonNode> entries)
    {
        var title = Words(track.Title);
        if (title.Length == 0 || track.Seconds is < 8 or > 720) return [];
        return entries.Where(e => VideoId(e.Field("id")))
            .Where(e => Math.Abs(Duration(e) - track.Seconds) <= Math.Clamp(track.Seconds * .025, 4, 8))
            .Where(e => title.All(Words(e.Field("title")).Contains))
            .Where(e => Score(track with { Artist = "" }, e.Field("title"), "", Duration(e)) >= 0)
            .OrderBy(e => !Words(e.Field("title")).SequenceEqual(title))
            .ThenBy(e => Math.Abs(Duration(e) - track.Seconds))
            .ThenBy(e => !e.Field("channel").EndsWith(" - Topic", StringComparison.OrdinalIgnoreCase))
            .Select(e => Watch(e.Field("id"))).Distinct().Take(3).ToArray();
    }

    public static async Task<MatchPlan> Match(Track track, CancellationToken token)
    {
        var entries = await Flat("ytsearch6:" + track.Label + " audio", token);
        var best = entries.Where(e => VideoId(e.Field("id"))).Select(e => new
        {
            Id = e.Field("id"),
            Rank = Score(track, e.Field("title"), e.Field("channel"), Duration(e))
        }).Where(x => x.Rank >= 0)
            .OrderByDescending(x => x.Rank).FirstOrDefault();
        if (best != null) return new([Watch(best.Id)]);
        if (!Uri.TryCreate(track.Preview, UriKind.Absolute, out var preview) ||
            preview.Scheme != "https" || !preview.IsDefaultPort || !preview.Host.EndsWith(".scdn.co"))
            throw new Exception("No artist match and Spotify has no usable preview to verify other uploads.");

        var byTitle = await Flat("ytsearch15:\"" + track.Title.Replace("\"", "") + "\" song", token);
        var alternatives = Alternatives(track, byTitle.Concat(entries));
        if (alternatives.Length == 0)
            throw new Exception("No recordings with a matching title and duration were found.");
        return new(alternatives, preview);
    }
}
