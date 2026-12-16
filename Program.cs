namespace Mp3Converter;

static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
        using var mutex = new Mutex(true, @"Local\mp3-converter-windows", out bool first);
        if (!first) { MessageBox.Show("MP3 Converter is already open."); return; }
        Application.Run(new MainWindow());
    }
}
