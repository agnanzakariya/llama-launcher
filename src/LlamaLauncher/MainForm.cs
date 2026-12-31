using System.Diagnostics;

namespace LlamaLauncher;

sealed class MainForm : Form
{
    const string Title = "Llama Launcher";
    const double GB = 1L << 30;

    readonly string configPath;
    readonly LauncherConfig config;
    readonly string logPath = Path.Combine(LauncherConfig.DataDir, "llama-server.log");
    readonly ServerRunner runner;
    readonly System.Windows.Forms.Timer timer = new() { Interval = 300 };
    (RunState, string)? shown;

    readonly NotifyIcon tray = new() { Text = Title, Visible = true };
    readonly ToolStripMenuItem trayStop = new("Hentikan model");
    FormWindowState restoreState = FormWindowState.Normal;
    bool loaded, exiting, hintShown;

    readonly Label serverText = Info(), ollamaText = Info(), dirsText = Info(), status = Info();
    readonly ListView list = new()
    {
        Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false,
        HideSelection = false, HeaderStyle = ColumnHeaderStyle.Nonclickable, MinimumSize = new(0, 160)
    };
    readonly ComboBox ctx = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 90 };
    readonly CheckBox auto = new() { Text = "Jalankan otomatis saat Windows menyala", AutoSize = true, Margin = new(16, 6, 3, 3) };
    readonly TextBox apiPort = new() { Width = 70 }, llamaPort = new() { Width = 70 };
    readonly Button run, stop, chat;

    /// <param name="show">Sinyal dari launcher kedua untuk menampilkan jendela ini.</param>
    public MainForm(string configPath, bool autoRun, WaitHandle show)
    {
        this.configPath = configPath;
        config = LauncherConfig.Load(configPath);
        config.ModelDirs ??= ModelScanner.DefaultModelDirs();
        if (!File.Exists(config.LlamaServer)) config.LlamaServer = ModelScanner.FindLlamaServer();
        if (ModelScanner.AsOllamaStore(config.OllamaStore).Length == 0) config.OllamaStore = ModelScanner.FindOllamaStore();
        runner = new ServerRunner(logPath);

        Text = Title;
        using (var icon = typeof(MainForm).Assembly.GetManifestResourceStream("icon")!) Icon = tray.Icon = new Icon(icon);
        Font = new Font("Segoe UI", 9.5f);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new(820, 560);
        MinimumSize = new(740, 520);
        StartPosition = FormStartPosition.CenterScreen;

        run = MakeButton("Jalankan", async () => await StartModel(true));
        stop = MakeButton("Hentikan", async () => await runner.StopAsync());
        chat = MakeButton("Buka chat", () => Open($"http://127.0.0.1:{runner.LlamaPort}"));
        BuildLayout();

        trayStop.Click += async (_, _) => await runner.StopAsync();
        tray.ContextMenuStrip = new ContextMenuStrip();
        tray.ContextMenuStrip.Items.AddRange([
            new ToolStripMenuItem("Buka Llama Launcher", null, (_, _) => ShowWindow()), trayStop, new ToolStripSeparator(),
            new ToolStripMenuItem("Keluar", null, (_, _) => { exiting = true; Close(); })]);
        tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowWindow(); };

        list.Columns.Add("Model", 540);
        list.Columns.Add("Ukuran", 90);
        list.Columns.Add("Sumber", 90);
        list.ItemActivate += async (_, _) => await StartModel(true);
        ctx.Items.AddRange(["4096", "8192", "16384", "32768"]);
        ctx.SelectedItem = $"{config.Ctx}";
        if (ctx.SelectedIndex < 0) ctx.SelectedItem = "8192";
        apiPort.Text = $"{config.OllamaPort}";
        llamaPort.Text = $"{config.LlamaPort}";
        auto.Checked = Autostart.Enabled;
        auto.Click += (_, _) =>
        {
            try { Autostart.Enabled = auto.Checked; }
            catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException) { Warn("Autostart gagal diubah: " + e.Message); }
            auto.Checked = Autostart.Enabled;
        };

        RefreshModels();
        if (autoRun) WindowState = FormWindowState.Minimized;
        Shown += async (_, _) =>
        {
            loaded = true;
            var wait = ThreadPool.RegisterWaitForSingleObject(show, (_, _) => BeginInvoke(ShowWindow), null, Timeout.Infinite, false);
            FormClosed += (_, _) => { wait.Unregister(null); tray.Dispose(); };
            if (!autoRun) return;
            Hide();
            await StartModel(false);
        };
        timer.Tick += (_, _) => ShowState();
        timer.Start();
        ShowState();
    }

    void ShowWindow()
    {
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = restoreState;
        Activate();
    }

    // Minimize: jendela disembunyikan, model tetap jalan, ikon tersisa di dekat jam.
    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (!loaded) return;
        if (WindowState != FormWindowState.Minimized) { restoreState = WindowState; return; }
        Hide();
        if (hintShown) return;
        hintShown = true;
        tray.ShowBalloonTip(4000, Title, "Launcher tetap berjalan di background. Klik ikon ini untuk membukanya lagi.", ToolTipIcon.Info);
    }

    void BuildLayout()
    {
        var box = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, Padding = new(14) };
        box.ColumnStyles.Add(new(SizeType.AutoSize));
        box.ColumnStyles.Add(new(SizeType.Percent, 100));
        box.ColumnStyles.Add(new(SizeType.AutoSize));
        var row = 0;
        void Path(string label, Label value, string button, Action click)
        {
            box.RowStyles.Add(new(SizeType.AutoSize));
            box.Controls.Add(new Label { Text = label, AutoSize = true, Margin = new(3, 7, 12, 3) }, 0, row);
            box.Controls.Add(value, 1, row);
            box.Controls.Add(MakeButton(button, click), 2, row++);
        }
        void Wide(Control control, bool fill = false)
        {
            box.RowStyles.Add(fill ? new(SizeType.Percent, 100) : new(SizeType.AutoSize));
            box.Controls.Add(control, 0, row);
            box.SetColumnSpan(control, 3);
            row++;
        }
        Path("llama-server", serverText, "Ubah…", PickServer);
        Path("Ollama", ollamaText, "Ubah…", PickOllama);
        Path("Folder model", dirsText, "Tambah…", AddFolder);
        Wide(new Label { Text = "Pilih model yang mau dijalankan:", AutoSize = true, Margin = new(3, 12, 3, 4) });
        Wide(list, true);
        Wide(Row(Caption("Konteks (token)"), ctx, auto, MakeButton("Muat ulang daftar", RefreshModels)));
        Wide(Row(Caption("Port API Ollama"), apiPort, Caption("Port llama.cpp / chat"), llamaPort, MakeButton("Port bawaan", () =>
        {
            apiPort.Text = $"{LauncherConfig.DefaultOllamaPort}";
            llamaPort.Text = $"{LauncherConfig.DefaultLlamaPort}";
        })));
        Wide(Row(run, stop, chat, MakeButton("Lihat log", () =>
        {
            if (File.Exists(logPath)) Open(logPath);
            else Warn("Belum ada log. Jalankan model dulu.");
        })));
        Wide(status);
        Controls.Add(box);
    }

    static Label Info() => new() { AutoSize = true, Margin = new(3, 7, 3, 3) };
    static Label Caption(string text) => new() { Text = text, AutoSize = true, Margin = new(3, 7, 3, 3) };

    static FlowLayoutPanel Row(params Control[] controls)
    {
        var panel = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, Margin = new(0, 6, 0, 0) };
        panel.Controls.AddRange(controls);
        return panel;
    }

    static Button MakeButton(string text, Action click)
    {
        var button = new Button { Text = text, AutoSize = true, Padding = new(6, 1, 6, 1) };
        button.Click += (_, _) => click();
        return button;
    }

    void Warn(string text) => MessageBox.Show(this, text, Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
    static void Open(string target) => Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();
    ModelInfo? Selected => list.SelectedItems.Count > 0 ? (ModelInfo)list.SelectedItems[0].Tag! : null;

    void RefreshModels()
    {
        var keep = Selected?.Path ?? config.LastModel;
        var exe = ModelScanner.FindOllamaExe();
        serverText.Text = config.LlamaServer.Length > 0 ? config.LlamaServer : "Tidak ditemukan";
        ollamaText.Text = $"Program: {(exe.Length > 0 ? exe : "tidak ditemukan")}\n" +
            $"Model: {(config.OllamaStore.Length > 0 ? config.OllamaStore : "tidak ditemukan")}";
        dirsText.Text = config.ModelDirs!.Count > 0 ? string.Join('\n', config.ModelDirs) : "Belum ada";
        list.BeginUpdate();
        list.Items.Clear();
        foreach (var m in ModelScanner.ScanGguf(config.ModelDirs).Concat(ModelScanner.ScanOllama(config.OllamaStore)).OrderBy(m => m.Size))
            list.Items.Add(new ListViewItem([m.Name, $"{m.Size / GB:0.0} GB", m.Source])
            {
                Tag = m, Selected = string.Equals(m.Path, keep, StringComparison.OrdinalIgnoreCase)
            });
        if (list.Items.Count > 0 && list.SelectedItems.Count == 0) list.Items[0].Selected = true;
        list.EndUpdate();
        config.Save(configPath);
    }

    /// <param name="ask">false saat autostart: pakai model terakhir tanpa bertanya.</param>
    async Task StartModel(bool ask)
    {
        var model = Selected;
        if (!ask && !string.Equals(model?.Path, config.LastModel, StringComparison.OrdinalIgnoreCase))
        {
            ShowWindow();
            status.Text = "Belum ada model terakhir. Pilih model lalu klik Jalankan.";
            return;
        }
        if (model is null || config.LlamaServer.Length == 0)
        {
            ShowWindow();
            Warn("Pilih model dan llama-server dulu.");
            return;
        }
        if (!LauncherConfig.TryParsePorts(apiPort.Text, llamaPort.Text, out var api, out var llama))
        {
            ShowWindow();
            Warn("Port harus angka 1024 sampai 65535, dan keduanya harus berbeda.");
            return;
        }
        run.Enabled = false;
        try
        {
            await runner.StopAsync();
            var free = Memory.Free;
            if (ask && model.Size > free * 0.9 && MessageBox.Show(this,
                $"Model ini {model.Size / GB:0.0} GB, RAM kosong {free / GB:0.0} GB. Komputer bisa menjadi sangat lambat. Tetap jalankan?",
                "RAM mungkin tidak cukup", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            (config.LastModel, config.Ctx, config.OllamaPort, config.LlamaPort) = (model.Path, int.Parse((string)ctx.SelectedItem!), api, llama);
            config.Save(configPath);
            await runner.StartAsync(config.LlamaServer, model.Path,
                config.Aliases.GetValueOrDefault(model.Path, model.Name), config.Ctx, api, llama);
        }
        finally { run.Enabled = true; }
    }

    void ShowState()
    {
        var now = (runner.State, runner.Error);
        if (shown == now) return;
        shown = now;
        status.Text = runner.State switch
        {
            RunState.Loading => "Memuat model…",
            RunState.Running => $"Berjalan: {runner.Model}\nAPI Ollama di 127.0.0.1:{runner.OllamaPort}",
            RunState.Failed => "Gagal: " + runner.Error,
            _ => "Berhenti."
        };
        var busy = runner.State is RunState.Loading or RunState.Running;
        run.Text = busy ? "Terapkan / ganti model" : "Jalankan";
        stop.Enabled = trayStop.Enabled = busy;
        var tip = $"{Title} - {status.Text.Split('\n')[0]}";
        tray.Text = tip.Length > 120 ? tip[..120] + "…" : tip;
        chat.Enabled = runner.State == RunState.Running;
        if (runner.State == RunState.Failed && !Visible && loaded) ShowWindow();
    }

    void PickServer()
    {
        using var dialog = new OpenFileDialog { Title = "Pilih llama-server.exe", Filter = "llama-server|llama-server.exe" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        config.LlamaServer = dialog.FileName;
        RefreshModels();
    }

    void PickOllama()
    {
        using var dialog = new FolderBrowserDialog { Description = "Pilih folder model Ollama (berisi manifests dan blobs)", UseDescriptionForTitle = true };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var store = ModelScanner.AsOllamaStore(dialog.SelectedPath);
        if (store.Length == 0) { Warn("Folder itu tidak berisi model Ollama."); return; }
        config.OllamaStore = store;
        RefreshModels();
    }

    void AddFolder()
    {
        using var dialog = new FolderBrowserDialog { Description = "Pilih folder berisi file .gguf", UseDescriptionForTitle = true };
        if (dialog.ShowDialog(this) != DialogResult.OK || config.ModelDirs!.Contains(dialog.SelectedPath, StringComparer.OrdinalIgnoreCase)) return;
        config.ModelDirs!.Add(dialog.SelectedPath);
        RefreshModels();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!exiting && e.CloseReason == CloseReason.UserClosing && runner.State is RunState.Loading or RunState.Running
            && MessageBox.Show(this,
                "Menutup launcher akan menghentikan model. Pakai minimize kalau model harus tetap jalan. Tutup sekarang?",
                Title, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
            e.Cancel = true;
        base.OnFormClosing(e);
        if (!e.Cancel) Task.Run(runner.StopAsync).Wait(TimeSpan.FromSeconds(8));
    }
}
