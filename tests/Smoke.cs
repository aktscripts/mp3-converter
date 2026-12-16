using Microsoft.Web.WebView2.Core;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Runtime.InteropServices;

namespace Mp3Converter;

partial class MainWindow
{
    // Exercise the real downloader on a generated video without fetching any third-party audio.
    static async Task Serve(TcpListener server, byte[] sample, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            using var client=await server.AcceptTcpClientAsync(token);
            using var stream=client.GetStream();
            using var reader=new StreamReader(stream);
            var first=await reader.ReadLineAsync(token);
            while (await reader.ReadLineAsync(token) is {Length:>0}) {}
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: video/mp4\r\nContent-Length: {sample.Length}\r\nConnection: close\r\n\r\n"),token);
            if (first?.StartsWith("GET ")==true) await stream.WriteAsync(sample,token);
        }
    }

    async partial void OnReady()
    {
        var target = Path.Combine(AppContext.BaseDirectory,"Checks");
        string FileAt(string f)=>Path.Combine(target,f);
        void Log(string s)=>File.AppendAllText(FileAt("status.txt"),s+Environment.NewLine);
        async Task Capture(string name)
        {
            await Task.Delay(550);
            using var stream=File.Create(FileAt(name+".png"));
            await view.CoreWebView2.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png,stream);
        }
        void Check(bool ok, string label)
        {
            if(!ok) throw new Exception(label);
            Log("PASS "+label);
        }
        try
        {
            Directory.CreateDirectory(target);
            File.WriteAllText(FileAt("status.txt"),"Starting\n");
            // Keep machine-specific folder names out of public screenshots.
            library=new Library{Folder=@"D:\Music\MP3 Converter"};
            RefreshUI();
            await Capture("preview");
            library=new Library{Folder=target};
            var js=view.CoreWebView2.ExecuteScriptAsync;
            Check((await js("document.querySelectorAll('#info').length"))=="0","Removed information button");
            await js("document.getElementById('url').value='https://example.org/invalid';document.querySelector('form').requestSubmit()");
            await Task.Delay(220);
            Check((await js("document.getElementById('toast').textContent")).Contains("YouTube"),"Invalid link rejected");
            await js("document.getElementById('toast').hidden=true;document.getElementById('url').value='';send('rate','192')");
            await Task.Delay(250);
            Check(library.Rate==192,"Bridge bitrate change");
            Enqueue([FileAt("sample.mp4"),FileAt("sample.mp4"),FileAt("tags.mp3")],true);
            for (int i=0;i<200 && active!=null;i++) await Task.Delay(100);
            await Capture("queue");
            foreach(var j in jobs) Log(j.Title+" "+j.Status+" "+j.Error);
            Check(library.History.Count==3 && library.History.DistinctBy(h=>h.Path).Count()==3,"Saved three unique outputs");
            await js("document.getElementById('history').click()");
            await Capture("history");
            Check((await js("document.querySelectorAll('.row').length"))=="3","History view");
            using(var listener=new TcpListener(IPAddress.Loopback,0))
            using(var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(30)))
            {
                listener.Start();
                var server=Serve(listener,File.ReadAllBytes(FileAt("sample.mp4")),timeout.Token);
                var sampleUrl=$"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/conversion-test.mp4";
                var result=await Media.ConvertTrack(new Track("YouTube",sampleUrl,"test"),target,192,(_,_,_)=>{},timeout.Token);
                timeout.Cancel();
                try { await server; } catch(OperationCanceledException) {}
                Check(new FileInfo(result.Path).Length>40000,"yt-dlp and FFmpeg end to end on loopback");
            }
            Check(Sources.Parse("https://youtu.be/BaW_jenozKc?t=1").Url.EndsWith("BaW_jenozKc"),"YouTube short link");
            Check(Sources.Parse("https://www.youtube.com/playlist?list=PL123456789").Url.EndsWith("PL123456789"),"YouTube playlist");
            Check(Media.SafeName("CON")=="_CON" && Media.SafeName("A/B")=="A_B","Windows filenames");
            Check(Sources.Score(new Track("Spotify","","Song","Artist",120),"Song (Cover)","Artist",120)<0,"Reject cover");
            var original=new Track("Spotify","","Evening Light","First Credit",97.3);
            JsonObject Video(string id, string title, double seconds) => new()
                { ["id"]=id, ["title"]=title, ["channel"]="Different Credit - Topic", ["duration"]=seconds };
            var options=Sources.Alternatives(original, [
                Video("aaaaaaaaaaa","Evening Light (Live)",97), Video("bbbbbbbbbbb","Evening Light",101),
                Video("ccccccccccc","Evening Light",97), Video("ddddddddddd","Another Recording",97),
                Video("eeeeeeeeeee","Evening Light",110)]);
            Check(options.Length==2 && options[0].EndsWith("ccccccccccc"),"Alternate credits prioritise the closest duration and filter live versions");
            var featured = original with {Title="Evening Light (feat. Guest)", Artist="First Credit, Guest", Album="Twilight"};
            var wrong=Video("ddddddddddd","Another Recording",97);
            var alternate=Video("eeeeeeeeeee","Evening Light (lyrics)",97);
            var official=Video("fffffffffff","Evening Light",97);
            var browse=Video("MPREb_not_a_video","Evening Light",97);
            foreach (var item in new[]{wrong,alternate,official,browse}) item["channel"]="First Credit";
            official["album"]="Twilight";
            var ranked=Sources.Rank(featured,[wrong,browse,alternate,official]);
            Check(ranked.Length==2 && ranked[0].Url.EndsWith("fffffffffff"),"Prefer album recordings, tolerate feature suffixes and skip browse pages");
            Check(Sources.Score(original with {Title="Evening Light (Reprise)"},"Evening Light","First Credit",97)<0,
                "Reject missing version label");
            Check(Sources.Score(original,"Evening Light (Official Video)","First Credit",97)>=0,
                "Allow official video suffix");
            var tags=TrackTags.Merge(featured,wrong,"Other album",false);
            Check(tags.Title==featured.Title && tags.Artist==featured.Artist && tags.Album=="Twilight"
                && tags.PrimaryArtist=="First Credit","Prefer source credits and album");
            Check(TrackTags.Merge(original,wrong,"Other album",true).Album=="","Do not import an unrelated reupload's album");
            Check(TrackTags.Merge(original,wrong,"Twilight",false).Album=="Twilight","Fill a missing album from YouTube Music");
            var card=TrackTags.FromPage(original, """
                <meta name="music:album" content="https://open.spotify.com/album/abcdefghij123456789012"/>
                <a href="/album/abcdefghij123456789012"><img alt=""/><span>Day &amp; Night</span><div>Album • 2026</div></a>
                """);
            Check(card.Album=="Day & Night","Keep the release type and year out of the album name");

            // Compare a shifted, attenuated excerpt with its source and an unrelated recording.
            float[] Noise(int seed)
            {
                var rng=new Random(seed);
                return Enumerable.Range(0,8000*22).Select(_=>rng.NextSingle()-.5f).ToArray();
            }
            float[] Features(float[] samples) => AudioMatch.Features(MemoryMarshal.AsBytes(samples.AsSpan()).ToArray(), default);
            var signal=Noise(62);
            var snippet=signal.Skip(52837).Take(80000).Select(x=>x*.63f).ToArray();
            var features=Features(snippet);
            Check(AudioMatch.Matches(features,Features(signal),default),"Recognise an offset preview at a different volume");
            var unrelated=Noise(21);
            Array.Copy(signal,52837,unrelated,52837,24000);
            Check(!AudioMatch.Matches(features,Features(unrelated),default),"Reject a shared intro with unrelated audio");
            Check(!AudioMatch.Matches(Features(new float[80000]),Features(new float[96000]),default),"Reject silence");
            if (Environment.GetEnvironmentVariable("MP3_NETWORK_CHECK")=="1")
            {
                using var cts=new CancellationTokenSource(TimeSpan.FromSeconds(65));
                var song=(await Sources.Expand(Sources.Parse("https://open.spotify.com/track/4cOdK2wGLETKBW3PvgPWqT"),cts.Token)).Single();
                song=await TrackTags.Spotify(song,cts.Token);
                Check(song.Title=="Never Gonna Give You Up" && song.Art.Length>0 && song.Year=="1987" &&
                    song.Number=="1" && song.Album=="Whenever You Need Somebody","Live Spotify metadata");
                var plan=await Sources.Match(song,cts.Token);
                Check(plan.Preview==null,"Direct artist match skips preview comparison");
                Check(plan.FromMusic && plan.Videos.First().Album==song.Album,"Live YouTube Music album match");
                var match=plan.Videos.First().Url;
                Log("YouTube Music match "+match);
                var meta=await Media.Yt(["--no-playlist","--no-warnings","--simulate","--print","video:%(.{title,artist,track,album,channel,uploader,ext,duration})j","-f","ba/b","--",match],cts.Token);
                Log("YouTube metadata "+meta);
                Check(meta.Contains("Never Gonna Give You Up",StringComparison.OrdinalIgnoreCase),"Matched video");
                var playlist=await Sources.Expand(Sources.Parse("https://open.spotify.com/playlist/37i9dQZF1DXcBWIGoYBM5M"),cts.Token);
                Check(playlist.Count>0,"Spotify public playlist ("+playlist.Count+")");
                var itemTags=await TrackTags.Spotify(playlist.First(),cts.Token);
                Check(itemTags.Art.Length>0 && itemTags.Album.Length>0,"Playlist items use track artwork and album");
                var album=await Sources.Expand(Sources.Parse("https://open.spotify.com/album/4aawyAB9vmqN3uQ7FjRGTy"),cts.Token);
                Check(album.Count>1 && album.All(t=>t.PrimaryArtist=="Pitbull" && t.Album=="Global Warming" && t.Art.Length>0)
                    && album.First().Artist.Contains("Sensato"),"Album grouping with per-song guest credits");
            }
            Log("DONE");
        }
        catch (Exception ex) { Log("FAILED "+ex); }
        finally { Close(); }
    }
}
