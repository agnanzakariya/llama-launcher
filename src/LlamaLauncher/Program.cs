namespace LlamaLauncher;

static class Program
{
    /// <summary>
    /// --auto            jalankan model terakhir di background (dipakai autostart)
    /// --import FILE     ambil pengaturan dari launcher.json lain bila belum punya pengaturan
    /// </summary>
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        // Nama yang sama dipakai AppMutex di installer.
        using var mutex = new Mutex(true, "LlamaLauncherSingleInstance", out var first);
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, "LlamaLauncherShowWindow");
        if (!first)
        {
            // Sudah berjalan (mungkin di background): minta jendelanya ditampilkan.
            if (!args.Contains("--auto"))
            {
                Foreground.AllowOthers();
                show.Set();
            }
            return;
        }
        var path = LauncherConfig.DefaultPath;
        var import = Array.IndexOf(args, "--import");
        if (import >= 0 && import + 1 < args.Length && !File.Exists(path))
            LauncherConfig.Load(args[import + 1]).Save(path);
        var form = new MainForm(path, args.Contains("--auto"), show);
        Application.Run(form);
        if (form.PendingSetup is not { } setup) return;
        mutex.Dispose(); // installer menolak jalan selama mutex ini masih ada
        System.Diagnostics.Process.Start(setup)?.Dispose();
    }
}
