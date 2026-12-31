namespace LlamaLauncher;

static class Program
{
    /// <summary>
    /// --auto            jalankan model terakhir dalam keadaan minimize (dipakai autostart)
    /// --import FILE     ambil pengaturan dari launcher.json lain bila belum punya pengaturan
    /// </summary>
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        // Nama yang sama dipakai AppMutex di installer.
        using var mutex = new Mutex(true, "LlamaLauncherSingleInstance", out var first);
        if (!first)
        {
            if (!args.Contains("--auto"))
                MessageBox.Show("Launcher sudah terbuka. Cek taskbar.", "Llama Launcher");
            return;
        }
        var path = LauncherConfig.DefaultPath;
        var import = Array.IndexOf(args, "--import");
        if (import >= 0 && import + 1 < args.Length && !File.Exists(path))
            LauncherConfig.Load(args[import + 1]).Save(path);
        Application.Run(new MainForm(path, args.Contains("--auto")));
    }
}
