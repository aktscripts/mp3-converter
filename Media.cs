using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Mp3Converter;

record Saved(string Title, string Source, int Rate, string Path, DateTime Time, string Link);
static class Media
{
#if CHECKS
    static readonly string Tools = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "tools"));
#else
    static readonly string Tools = Path.Combine(AppContext.BaseDirectory, "tools");
#endif
    static readonly string FFmpeg = File.Exists(Path.Combine(Tools, "ffmpeg.exe")) ? Tools :
        Path.Combine(Tools, "ffmpeg-9.1-essentials_build", "bin");
    static readonly string Node = Path.Combine(Tools, "node.exe");
    static async Task<string> Run(string name, IEnumerable<string> args, CancellationToken token,
        Action<string>? progress = null, string? work = null)
    {
        token.ThrowIfCancellationRequested();
        var info = new ProcessStartInfo(Path.Combine(name == "yt-dlp" ? Tools : FFmpeg, name + ".exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = work ?? Tools
        };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        if (work != null) info.Environment["TEMP"] = info.Environment["TMP"] = work;
        using var task = Process.Start(info) ?? throw new Exception($"Cannot start {name}.");
        using var registration = token.Register(() => { try { task.Kill(true); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { } });
        var errors = task.StandardError.ReadToEndAsync();
        var output = new StringBuilder();
        while (await task.StandardOutput.ReadLineAsync() is string line)
        {
            if (line.StartsWith("PROGRESS:") || line.StartsWith("out_time_us=")) progress?.Invoke(line);
            else if (!string.IsNullOrWhiteSpace(line)) output.AppendLine(line);
        }
        await task.WaitForExitAsync();
        var error = await errors;
        token.ThrowIfCancellationRequested();
        if (task.ExitCode != 0)
        {
            var reason = error.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault(s => s.Contains("ERROR:")) ??
                         error.Split('\n', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? $"{name} failed.";
            reason = reason.Replace("ERROR:", "").Trim();
            throw new Exception(reason.Length > 240 ? reason[..240] + "…" : reason);
        }
        return output.ToString();
    }
    internal static Task<string> Yt(string[] args, CancellationToken token, Action<string>? progress = null, string? work = null) =>
        Run("yt-dlp", ["--ignore-config","--encoding","utf-8","--no-cache-dir","--js-runtimes",
            File.Exists(Node) ? "node:" + Node : "node",
            "--ffmpeg-location", FFmpeg,"--socket-timeout","20","--retries","2","--extractor-retries","2", ..args], token, progress, work);

    public static string SafeName(string title)
    {
        var name = string.Concat(title.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim();
        if (name.Length > 120) name = name[..(char.IsHighSurrogate(name[119]) ? 119 : 120)];
        name = name.TrimEnd('.', ' ');
        if (name.Length == 0) return "Audio";
        if (Regex.IsMatch(name, @"^(CON|AUX|NUL|PRN|LPT\d|COM\d)(\.|$)", RegexOptions.IgnoreCase)) name = "_" + name;
        return name;
    }
    static string Commit(string temp, string folder, string title)
    {
        string stem = SafeName(title);
        for (int i = 1; ; i++)
        {
            var target = Path.Combine(folder, stem + (i == 1 ? "" : $" ({i})") + ".mp3");
            try { File.Move(temp, target); return target; }
            catch (IOException) when (File.Exists(target)) { }
        }
    }


    static async Task<float[]> Fingerprint(string file, string work, int seconds, CancellationToken token)
    {
        var pcm = Path.Combine(work, "comparison.pcm");
        await Run("ffmpeg", ["-v","error","-nostdin","-y","-protocol_whitelist","file,pipe","-i",file,
            "-t",seconds.ToString(CultureInfo.InvariantCulture),"-map","0:a:0","-ac","1","-ar","8000","-f","f32le",pcm],
            token, null, work);
        var bytes = await File.ReadAllBytesAsync(pcm, token);
        File.Delete(pcm);
        return await Task.Run(() => AudioMatch.Features(bytes, token), token);
    }

    record Downloaded(string Url, string File, string Cover, JsonNode Tags,
        string MusicAlbum = "", bool VerifiedAlternate = false);

    static async Task<Downloaded> Download(string url, string dir, Action<int> progress, CancellationToken token)
    {
        Directory.CreateDirectory(dir);
        string result = await Yt(["--no-playlist","--no-simulate","--no-warnings","--newline","--progress",
            "--progress-template","download:PROGRESS:%(progress._percent_str)s","--print",
            "after_move:%(.{title,artist,track,album,album_artist,track_number,release_year,channel,uploader,ext,duration})j","--write-thumbnail",
            "--match-filters","!is_live","-f","ba/b","-o","media.%(ext)s","--",url], token, line =>
        {
            if (double.TryParse(line[9..].TrimEnd('%', ' '), CultureInfo.InvariantCulture, out var v))
                progress((int)Math.Clamp(v, 0, 100));
        }, dir);
        if (string.IsNullOrWhiteSpace(result)) throw new Exception("This video is live or unavailable.");
        var data = JsonNode.Parse(result)!;
        var ext = data.Field("ext");
        if (!Regex.IsMatch(ext, @"^[a-zA-Z0-9]+$")) throw new Exception("Unsupported download format.");
        var cover = Directory.EnumerateFiles(dir).FirstOrDefault(f =>
            Path.GetExtension(f) is ".webp" or ".jpg" or ".png" or ".jpeg") ?? "";
        return new(url, Path.Combine(dir, "media." + ext), cover, data);
    }

    static async Task<Downloaded> Resolve(Track track, string work, Action<string, int, string> update, CancellationToken token)
    {
        if (track.Source != "Spotify")
        {
            update("Connecting", 5, track.Label);
            return await Download(track.Url, work, p => update("Downloading", 5 + p * 65 / 100, track.Label), token);
        }

        update("Searching YouTube Music", 2, track.Label);
        var plan = await Sources.Match(track, token);
        var attempted = new HashSet<string>();
        Exception? lastError = null;
        while (plan.Preview == null)
        {
            foreach (var song in plan.Videos)
            {
                if (!attempted.Add(song.Url)) continue;
                token.ThrowIfCancellationRequested();
                update(attempted.Count == 1 ? "Connecting" : "Trying another match", 5, track.Label);
                try
                {
                    var dir = Path.Combine(work, $"download-{attempted.Count}");
                    var recording = await Download(song.Url, dir,
                        p => update("Downloading", 5 + p * 65 / 100, track.Label), token);
                    return recording with { MusicAlbum = song.Album };
                }
                catch (Exception ex) when (!token.IsCancellationRequested && ex is not IOException)
                {
                    lastError = ex;
                }
            }
            if (!plan.FromMusic) throw new Exception("Couldn’t download the matched recording. " + lastError?.Message, lastError);
            update("Searching YouTube", 3, track.Label);
            plan = await Sources.Match(track, token, useMusic: false);
        }

        update("Checking Spotify preview", 5, track.Label);
        var clip = Path.Combine(work, "preview.mp3");
        using (var response = await Sources.Client.GetAsync(plan.Preview, HttpCompletionOption.ResponseHeadersRead, token))
        {
            response.EnsureSuccessStatusCode();
            await response.Content.LoadIntoBufferAsync(4 * 1024 * 1024, token);
            await File.WriteAllBytesAsync(clip, await response.Content.ReadAsByteArrayAsync(token), token);
        }
        var preview = await Fingerprint(clip, work, 35, token);
        File.Delete(clip);
        if (preview.Length < AudioMatch.MinimumFeatures) throw new Exception("The Spotify preview is too short to confirm a match.");

        int compared = 0;
        lastError = null;
        for (int i = 0; i < plan.Videos.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            int start = 6 + i * 64 / plan.Videos.Length;
            string dir = Path.Combine(work, $"candidate-{i}");
            string status = $"Checking audio {i + 1}/{plan.Videos.Length}";
            update(status, start, track.Label);
            try
            {
                var candidate = await Download(plan.Videos[i].Url, dir,
                    p => update(status, start + p * 60 / (100 * plan.Videos.Length), track.Label), token);
                var audio = await Fingerprint(candidate.File, dir, (int)Math.Ceiling(track.Seconds) + 10, token);
                compared++;
                if (await Task.Run(() => AudioMatch.Matches(preview, audio, token), token))
                    return candidate with { VerifiedAlternate = true };
            }
            catch (Exception ex) when (!token.IsCancellationRequested && ex is not IOException)
            {
                lastError = ex;
            }
        }
        if (compared == 0 && lastError != null)
            throw new Exception("Couldn’t check the suggested recordings. " + lastError.Message, lastError);
        throw new Exception("None of the recordings matched Spotify’s preview. No MP3 was saved.");
    }

    public static async Task<Saved> ConvertTrack(Track track, string folder, int rate,
        Action<string, int, string> update, CancellationToken token)
    {
        Directory.CreateDirectory(folder);
        var work = Directory.CreateDirectory(Path.Combine(folder, ".convert-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            string input = track.Local, url = track.Url, cover = "";
            if (input == "")
            {
                if (track.Source == "Spotify")
                {
                    update("Reading Spotify tags", 1, track.Label);
                    track = await TrackTags.Spotify(track, token);
                }
                var recording = await Resolve(track, work, update, token);
                url = recording.Url;
                input = recording.File;
                cover = recording.Cover;
                track = TrackTags.Merge(track, recording.Tags, recording.MusicAlbum, recording.VerifiedAlternate);
                if (Uri.TryCreate(track.Art, UriKind.Absolute, out var art) && art.Scheme == "https" &&
                    (art.Host.EndsWith(".spotifycdn.com") || art.Host == "i.scdn.co"))
                {
                    try
                    {
                        var bytes = await Sources.Client.GetByteArrayAsync(art, token);
                        var file = Path.Combine(work, "cover.jpg");
                        await File.WriteAllBytesAsync(file, bytes, token);
                        cover = file;
                    }
                    catch (Exception ex) when (!token.IsCancellationRequested && ex is HttpRequestException or TaskCanceledException) { }
                }
            }
            update("Reading audio", input == track.Local ? 1 : 71, track.Label);
            var info = JsonNode.Parse(await Run("ffprobe", ["-v","error","-protocol_whitelist","file,pipe",
                "-show_entries","format=duration:format_tags=artist,title,album:stream=index,codec_type,duration:stream_disposition=attached_pic",
                "-of","json","-i",input], token, null, work))!;
            var format = info["format"];
            double.TryParse(format.Field("duration"), CultureInfo.InvariantCulture, out var seconds);
            var audio = info["streams"]?.AsArray().FirstOrDefault(s => s.Field("codec_type") == "audio");
            if (audio == null) throw new Exception("No audio stream found in this file.");
            double.TryParse(audio.Field("duration"), CultureInfo.InvariantCulture, out var audioSeconds);
            var artStream = info["streams"]?.AsArray().FirstOrDefault(s => s?["disposition"].Field("attached_pic") == "1");
            if (track.Local != "")
            {
                var tags = format?["tags"];
                if (tags.Field("title") != "") track = track with { Title = tags.Field("title"), Artist = tags.Field("artist") };
            }
            var temp = Path.Combine(work, "out.mp3");
            async Task Encode(bool artwork)
            {
                int start = track.Local == "" ? 72 : 2;
                update("Converting", start, track.Label);
                List<string> args = ["-v", "error", "-nostdin", "-y", "-protocol_whitelist", "file,pipe", "-i", input];
                if (artwork && cover != "") args.AddRange(["-i", cover]);
                args.AddRange(["-map", "0:a:0", "-c:a", "libmp3lame", "-b:a", $"{rate}k", "-id3v2_version", "3", "-ac", "2"]);
                if (artwork) args.AddRange(["-map",cover!=""?"1:v:0":"0:"+artStream.Field("index"),"-c:v","mjpeg",
                    "-vf","scale=640:640:force_original_aspect_ratio=decrease","-disposition:v","attached_pic","-metadata:s:v","comment=Cover (front)"]);
                if (track.Local == "") args.AddRange(TrackTags.Arguments(track, url));
                args.AddRange(["-progress", "pipe:1", "-nostats", temp]);
                await Run("ffmpeg", args, token, line =>
                {
                    if (seconds > 0 && long.TryParse(line[12..], out var micro))
                        update("Converting", start + (int)((99 - start) * Math.Clamp(micro / 1e6 / seconds, 0, 1)), track.Label);
                }, work);
                var probe = await Run("ffprobe", ["-v","error","-select_streams","a:0","-show_entries",
                    "stream=codec_name,duration","-of","json","-i",temp], token, null, work);
                var output = JsonNode.Parse(probe)?["streams"]?.AsArray().FirstOrDefault();
                if (output.Field("codec_name") != "mp3" ||
                    !double.TryParse(output.Field("duration"), CultureInfo.InvariantCulture, out var duration) ||
                    duration <= 0 || duration + Math.Max(.5, audioSeconds * .02) < audioSeconds)
                    throw new Exception("MP3 verification failed. The audio was empty or incomplete.");
            }
            bool withImage = cover != "" || artStream != null;
            try { await Encode(withImage); }
            catch (Exception) when (withImage && !token.IsCancellationRequested) { await Encode(false); }
            token.ThrowIfCancellationRequested();
            if (new FileInfo(temp).Length < 100) throw new Exception("No usable audio found.");
            return new(track.Label, track.Source, rate, Commit(temp, folder, track.Label), DateTime.Now, url);
        }
        finally
        {
            try { System.IO.Directory.Delete(work, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
