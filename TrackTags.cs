using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Mp3Converter;

internal static class TrackTags
{
    // Fetch only the current track when it reaches the queue, including playlist items.
    public static async Task<Track> Spotify(Track track, CancellationToken token)
    {
        var id = track.Url.Split('/').Last();
        if (!Regex.IsMatch(id, "^[a-zA-Z0-9]{22}$")) return track;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(6));
        try
        {
            string html = await Sources.Client.GetStringAsync("https://open.spotify.com/track/" + id, limit.Token);
            return FromPage(track, html);
        }
        catch (Exception e) when (!token.IsCancellationRequested &&
            e is HttpRequestException or OperationCanceledException or RegexMatchTimeoutException)
        {
            return track;
        }
    }

    internal static Track FromPage(Track track, string html)
    {
        var timeout = TimeSpan.FromMilliseconds(400);
        string Meta(string key)
        {
            var pattern = $@"<meta\s+(?:name|property)=""{Regex.Escape(key)}""\s+content=""([^""]*)""";
            return WebUtility.HtmlDecode(Regex.Match(html, pattern, RegexOptions.IgnoreCase, timeout).Groups[1].Value);
        }
        var album = track.Album;
        var albumId = Regex.Match(Meta("music:album"), @"/album/([a-zA-Z0-9]{22})$").Groups[1].Value;
        if (album.Length == 0 && albumId.Length > 0)
        {
            var link = $@"<a\b[^>]*href=""/album/{albumId}""[^>]*>(.{{1,1200}}?)</a>";
            foreach (Match match in Regex.Matches(html, link, RegexOptions.Singleline, timeout))
            {
                // An album card can put a separate “Album • 2026” label after the name.
                album = Regex.Split(match.Groups[1].Value, "<[^>]+>")
                    .Select(text => WebUtility.HtmlDecode(text).Trim())
                    .FirstOrDefault(text => text.Length > 0) ?? "";
                if (album.Length > 0) break;
            }
        }
        var art = Meta("og:image");
        var date = Meta("music:release_date");
        var number = Meta("music:album:track");
        return track with {
            Album = album,
            Art = track.Art.Length == 0 ? art : track.Art,
            Year = Regex.IsMatch(date, @"^\d{4}(-\d\d(-\d\d)?)?$") ? date[..4] : track.Year,
            Number = int.TryParse(number, out int n) && n > 0 ? n.ToString() : track.Number
        };
    }

    static string First(params string[] options) => options.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s)) ?? "";

    internal static Track Merge(Track track, JsonNode tags, string musicAlbum, bool verifiedAlternate)
    {
        if (track.Source == "Spotify")
        {
            // A differently credited reupload might belong to another release.
            if (verifiedAlternate) return track;
            return track with { Album = First(track.Album, musicAlbum, tags.Field("album")) };
        }
        var artist = First(tags.Field("artist"), tags.Field("channel"), track.Artist);
        return track with {
            Title = First(tags.Field("track"), tags.Field("title"), track.Title),
            Artist = artist,
            Album = tags.Field("album"),
            AlbumArtist = First(tags.Field("album_artist"), artist.Split(',')[0].Trim()),
            Number = tags.Field("track_number"),
            Year = tags.Field("release_year")
        };
    }

    internal static IEnumerable<string> Arguments(Track track, string source)
    {
        yield return "-map_metadata";
        yield return "-1";
        foreach (var (key, value) in new (string, string)[] {
            ("title", track.Title), ("artist", track.Artist), ("album", track.Album),
            ("album_artist", track.PrimaryArtist), ("date", track.Year),
            ("track", track.Number), ("comment", source)
        })
        {
            if (string.IsNullOrWhiteSpace(value)) continue;
            yield return "-metadata";
            yield return key + "=" + value;
        }
    }
}
