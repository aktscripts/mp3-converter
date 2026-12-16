using System.Text.Json;

namespace Mp3Converter;

class Library
{
    public int Rate { get; set; } = 256;
    public string Folder { get; set; } = File.Exists(Path.Combine(AppContext.BaseDirectory, "installed.flag"))
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic, Environment.SpecialFolderOption.Create), "MP3 Converter")
        : Path.Combine(AppContext.BaseDirectory, "Music");
    public List<Saved> History { get; set; } = [];
}

class Job(Track track, int rate, string folder, bool expand)
{
    public string Id { get; } = Guid.NewGuid().ToString("N");
    public Track Track = track;
    public int Rate = rate;
    public string Folder = folder, Status = "Queued", Error = "", Title = track.Label;
    public int Percent = 0;
    public bool Expand = expand;
    public Saved? Result;
}

partial class MainWindow
{
    const string Formats = "*.mp3;*.wav;*.flac;*.m4a;*.aac;*.ogg;*.opus;*.aiff;*.wma;*.mp4;*.mkv;*.webm;*.mov;*.avi;*.m4v;*.mpg;*.mpeg;*.3gp;*.ts";
    readonly string data = Path.Combine(AppContext.BaseDirectory, "Data");
    string LibraryFile => Path.Combine(data, "library.json");
    Library library = new();
    readonly List<Job> jobs = [];
    Job? active;
    CancellationTokenSource? cancellation;
    bool closing;

    void Send(object msg)
    {
        if (!IsDisposed && !closing) view.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(msg, JsonSerializerOptions.Web));
    }
    void Notice(string text) => Send(new { notice = text });
    void RefreshUI()
    {
        Send(new
        {
            library.Rate,
            library.Folder,
            library.History,
            queue = jobs.Select(j => new
            {
                j.Id,
                j.Title,
                j.Status,
                j.Percent,
                j.Error,
                j.Rate,
                j.Track.Source,
                done = j.Result != null,
                active = j == active
            })
        });
    }
    void Save()
    {
        try
        {
            File.WriteAllText(LibraryFile + ".tmp", JsonSerializer.Serialize(library));
            File.Move(LibraryFile + ".tmp", LibraryFile, true);
        }
        catch (Exception ex) { Notice("Couldn’t save history. " + ex.Message); }
    }
    void Enqueue(IEnumerable<string> inputs, bool local)
    {
        int count = 0, invalid = 0;
        foreach (var s in inputs)
        {
            Track track;
            if (local)
            {
                if (!File.Exists(s) || !Formats.Split(';').Contains("*" + Path.GetExtension(s), StringComparer.OrdinalIgnoreCase)) { invalid++; continue; }
                track = new("Local", "", Path.GetFileNameWithoutExtension(s), Local: s);
            }
            else
            {
                try { track = Sources.Parse(s); }
                catch (Exception) { invalid++; continue; }
            }
            jobs.Add(new(track, library.Rate, library.Folder, !local && (track.Source == "Spotify" || track.Url.Contains("/playlist?"))));
            count++;
        }
        if (count > 0) Send(new { added = count, local });
        if (invalid > 0 || count == 0) Notice(count > 0 ? $"Skipped {invalid} unsupported items." :
            local ? "Choose an audio or video file." : "Paste a YouTube or public Spotify link.");
        RefreshUI();
        _ = Pump();
    }

    async Task Pump()
    {
        if (active != null || closing) return;
        while (!closing && jobs.Find(j => j.Status == "Queued") is Job job)
        {
            active = job;
            using var cts = new CancellationTokenSource();
            cancellation = cts;
            try
            {
                if (job.Expand)
                {
                    job.Status = "Reading link"; RefreshUI();
                    var tracks = await Sources.Expand(job.Track, cts.Token);
                    cts.Token.ThrowIfCancellationRequested();
                    if (tracks.Count == 0) throw new Exception("No public tracks found. Try an individual link.");
                    if (tracks.Count > 1)
                    {
                        jobs.InsertRange(jobs.IndexOf(job) + 1, tracks.Skip(1).Select(t => new Job(t, job.Rate, job.Folder, false)));
                        Notice($"Found {tracks.Count} tracks in the public listing.");
                    }
                    job.Track = tracks[0]; job.Title = job.Track.Label; job.Expand = false;
                }
                job.Result = await Media.ConvertTrack(job.Track, job.Folder, job.Rate, (state, pct, title) =>
                {
                    if (job.Status == state && job.Percent == pct && job.Title == title) return;
                    job.Status = state; job.Percent = pct; job.Title = title;
                    RefreshUI();
                }, cts.Token);
                job.Status = "Saved"; job.Percent = 100;
                library.History.Insert(0, job.Result);
                if (library.History.Count > 500) library.History.RemoveAt(500);
                Save();
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested) { jobs.Remove(job); }
            catch (Exception ex) { job.Status = "Failed"; job.Error = ex is OperationCanceledException ? "The server timed out. Try again." : ex.Message; }
            finally { active = null; cancellation = null; RefreshUI(); }
        }
        if (closing) Close();
    }
}
