namespace Mp3Converter;

static class Program
{
    [STAThread]
    static void Main()
    {
        ApplicationConfiguration.Initialize();
#if CHECKS
        const string mutexName = @"Local\mp3-converter-checks";
#else
        const string mutexName = @"Local\mp3-converter-windows";
#endif
        using var mutex = new Mutex(true, mutexName, out bool first);
        if (!first) { MessageBox.Show("MP3 Converter is already open."); return; }
        Application.Run(new MainWindow());
    }
}
