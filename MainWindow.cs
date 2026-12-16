using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Mp3Converter;

partial class MainWindow : Form
{
    const string Page = "https://converter.local/index.html";
    readonly WebView2 view = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.FromArgb(18, 18, 23) };

    public MainWindow()
    {
        Text = "MP3 Converter";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        FormBorderStyle = FormBorderStyle.None;
        BackColor = view.DefaultBackgroundColor;
        StartPosition = FormStartPosition.CenterScreen;
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;
        Size = new Size(Math.Min(area.Width, 950 * DeviceDpi / 96), Math.Min(area.Height, 740 * DeviceDpi / 96));
        MaximizedBounds = new Rectangle(Point.Empty, area.Size);
        Controls.Add(view);
        Shown += async (_, _) =>
        {
            try
            {
                Directory.CreateDirectory(data);
                if (File.Exists(LibraryFile))
                {
                    try { library = JsonSerializer.Deserialize<Library>(File.ReadAllText(LibraryFile)) ?? new(); }
                    catch (JsonException) { File.Copy(LibraryFile, LibraryFile + ".bak", true); }
                }
                var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(data, "WebView"));
                await view.EnsureCoreWebView2Async(env);
                var core = view.CoreWebView2;
                core.Settings.AreDefaultContextMenusEnabled = false;
                core.Settings.AreDevToolsEnabled = false;
                core.Settings.AreBrowserAcceleratorKeysEnabled = false;
                core.Settings.IsZoomControlEnabled = false;
                core.Settings.IsNonClientRegionSupportEnabled = true;
                core.SetVirtualHostNameToFolderMapping("converter.local", Path.Combine(AppContext.BaseDirectory, "web"), CoreWebView2HostResourceAccessKind.Deny);
                core.NavigationStarting += (_, e) => e.Cancel = e.Uri != Page;
                core.NewWindowRequested += (_, e) => e.Handled = true;
                core.WebMessageReceived += OnMessage;
                core.Navigate(Page);
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Cannot open MP3 Converter"); Close(); }
        };
        FormClosing += (_, e) =>
        {
            if (active == null) return;
            e.Cancel = true;
            if (!closing && MessageBox.Show(this, "Cancel pending conversions and close?", "MP3 Converter",
                MessageBoxButtons.YesNo) == DialogResult.Yes)
            {
                closing = true;
                cancellation?.Cancel();
            }
        };
    }

    static void Reveal(string path, bool select = false)
    {
        if (select && !File.Exists(path)) throw new Exception("File moved or deleted.");
        if (!select) Directory.CreateDirectory(path);
        var info = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
        if (select) info.ArgumentList.Add("/select,");
        info.ArgumentList.Add(path);
        Process.Start(info);
    }
    partial void OnReady();
    void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (e.Source != Page || closing) return;
        try
        {
            var m = JsonNode.Parse(e.WebMessageAsJson)!;
            var value = m.Field("value");
            var j = jobs.Find(x => x.Id == value);
            switch (m.Field("action"))
            {
                case "ready": RefreshUI(); OnReady(); return;
                case "close": BeginInvoke(Close); return;
                case "min": WindowState = FormWindowState.Minimized; return;
                case "max": WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized; return;
                case "paste": Send(new { paste = Clipboard.GetText() }); return;
                case "url": Enqueue(value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries), false); return;
                case "drop": Enqueue(e.AdditionalObjects.OfType<CoreWebView2File>().Select(f => f.Path), true); return;
                case "files":
                    BeginInvoke(() =>
                    {
                        using var dialog = new OpenFileDialog { Multiselect = true, Filter = "Audio and video|" + Formats };
                        if (dialog.ShowDialog(this) == DialogResult.OK) Enqueue(dialog.FileNames, true);
                    }); return;
                case "rate": if (int.TryParse(value, out var rate) && rate is 128 or 192 or 256 or 320) library.Rate = rate; Save(); break;
                case "change":
                    BeginInvoke(() =>
                    {
                        using var dialog = new FolderBrowserDialog { InitialDirectory = library.Folder, Description = "Save MP3s to", UseDescriptionForTitle = true };
                        if (dialog.ShowDialog(this) == DialogResult.OK) { library.Folder = dialog.SelectedPath; Save(); RefreshUI(); }
                    }); return;
                case "folder": Reveal(library.Folder); return;
                case "reveal": if (j?.Result != null) Reveal(j.Result.Path, true); return;
                case "historyFile": if (int.TryParse(value, out int i) && i >= 0 && i < library.History.Count) Reveal(library.History[i].Path, true); return;
                case "remove": if (j != null) { if (active == j) cancellation?.Cancel(); else jobs.Remove(j); } break;
                case "cancelAll": jobs.RemoveAll(x => x != active && x.Status == "Queued"); cancellation?.Cancel(); break;
                case "retry": if (j?.Status == "Failed") { j.Status = "Queued"; j.Percent = 0; j.Error = ""; _ = Pump(); } break;
                case "clear": jobs.RemoveAll(x => x.Result != null || x.Status == "Failed"); break;
                case "erase": library.History.Clear(); Save(); break;
            }
            RefreshUI();
        }
        catch (Exception ex) { Notice(ex.Message); }
    }
}
