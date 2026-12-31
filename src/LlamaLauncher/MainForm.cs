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
    readonly ToolStripMenuItem trayStop = new("Stop model");
    FormWindowState restoreState = FormWindowState.Normal;
    bool loaded, exiting, hintShown;

    readonly System.Windows.Forms.Timer updateTimer = new() { Interval = (int)TimeSpan.FromHours(6).TotalMilliseconds };
    readonly Label updateText = Info();
    readonly FlowLayoutPanel updateBar;
    readonly Button updateNow;
    UpdateInfo? update;
    Version? notified;

    /// <summary>Installer yang harus dijalankan Program setelah aplikasi ini tertutup.</summary>
    public ProcessStartInfo? PendingSetup { get; private set; }

    readonly Label serverText = Info(), ollamaText = Info(), dirsText = Info(), status = Info();
    readonly ListView list = new()
    {
        Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false,
        HideSelection = false, HeaderStyle = ColumnHeaderStyle.Nonclickable, MinimumSize = new(0, 110)
    };
    readonly ComboBox ctx = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 90 };
    readonly CheckBox auto = new() { Text = "Start automatically with Windows", AutoSize = true, Margin = new(6, 6, 3, 3) };
    readonly CheckBox autoUpdate = new() { Text = "Check for updates automatically", AutoSize = true, Margin = new(16, 6, 3, 3) };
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
        ClientSize = new(820, 655);
        MinimumSize = new(740, 635);
        StartPosition = FormStartPosition.CenterScreen;

        run = MakeButton("Run", async () => await StartModel(true));
        stop = MakeButton("Stop", async () => await runner.StopAsync());
        chat = MakeButton("Open chat", () => Open($"http://127.0.0.1:{runner.LlamaPort}"));
        updateNow = MakeButton("Update now", async () => await InstallUpdate());
        updateBar = Row(updateText, updateNow, MakeButton("What's new", () => Open(update!.PageUrl)));
        updateBar.BackColor = Color.FromArgb(255, 240, 200);
        updateBar.Padding = new(6);
        updateBar.Visible = false;
        BuildLayout();

        trayStop.Click += async (_, _) => await runner.StopAsync();
        tray.ContextMenuStrip = new ContextMenuStrip();
        tray.ContextMenuStrip.Items.AddRange([
            new ToolStripMenuItem("Open Llama Launcher", null, (_, _) => ShowWindow()), trayStop,
            new ToolStripMenuItem("Check for updates", null, async (_, _) => await CheckForUpdates(true)), new ToolStripSeparator(),
            new ToolStripMenuItem("Exit", null, (_, _) => { exiting = true; Close(); })]);
        tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowWindow(); };
        tray.BalloonTipClicked += (_, _) => ShowWindow();

        list.Columns.Add("Model", 540);
        list.Columns.Add("Size", 90);
        list.Columns.Add("Source", 90);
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
            catch (Exception e) when (e is UnauthorizedAccessException or System.Security.SecurityException) { Warn("Could not change autostart: " + e.Message); }
            auto.Checked = Autostart.Enabled;
        };

        autoUpdate.Checked = config.AutoUpdateCheck;
        autoUpdate.Click += (_, _) => { config.AutoUpdateCheck = autoUpdate.Checked; config.Save(configPath); };

        RefreshModels();
        if (autoRun) WindowState = FormWindowState.Minimized;
        Shown += async (_, _) =>
        {
            loaded = true;
            var wait = ThreadPool.RegisterWaitForSingleObject(show, (_, _) => BeginInvoke(ShowWindow), null, Timeout.Infinite, false);
            FormClosed += (_, _) => { wait.Unregister(null); tray.Dispose(); };
            Updater.CleanUp();
            updateTimer.Tick += async (_, _) => { if (config.AutoUpdateCheck) await CheckForUpdates(false); };
            updateTimer.Start();
            if (autoRun)
            {
                Hide();
                await StartModel(false);
            }
            if (config.AutoUpdateCheck) await CheckForUpdates(false);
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
        tray.ShowBalloonTip(4000, Title, "Still running in the background. Click this icon to open it again.", ToolTipIcon.Info);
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
        Wide(updateBar);
        Path("llama-server", serverText, "Change…", PickServer);
        Path("Ollama", ollamaText, "Change…", PickOllama);
        Path("Model folders", dirsText, "Add…", AddFolder);
        Wide(new Label { Text = "Choose a model to run:", AutoSize = true, Margin = new(3, 12, 3, 4) });
        Wide(list, true);
        Wide(Row(Caption("Context (tokens)"), ctx, MakeButton("Refresh list", RefreshModels)));
        Wide(Row(auto, autoUpdate));
        Wide(Row(Caption("Ollama API port"), apiPort, Caption("llama.cpp / chat port"), llamaPort, MakeButton("Default ports", () =>
        {
            apiPort.Text = $"{LauncherConfig.DefaultOllamaPort}";
            llamaPort.Text = $"{LauncherConfig.DefaultLlamaPort}";
        })));
        Wide(Row(run, stop, chat, MakeButton("View log", () =>
        {
            if (File.Exists(logPath)) Open(logPath);
            else Warn("There is no log yet. Run a model first.");
        }), MakeButton("Check for updates", async () => await CheckForUpdates(true))));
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
        serverText.Text = config.LlamaServer.Length > 0 ? config.LlamaServer : "Not found";
        ollamaText.Text = $"Program: {(exe.Length > 0 ? exe : "not found")}\n" +
            $"Models: {(config.OllamaStore.Length > 0 ? config.OllamaStore : "not found")}";
        dirsText.Text = config.ModelDirs!.Count > 0 ? string.Join('\n', config.ModelDirs) : "None yet";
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
            status.Text = "No model has been run yet. Choose one and click Run.";
            return;
        }
        if (model is null || config.LlamaServer.Length == 0)
        {
            ShowWindow();
            Warn("Choose a model and llama-server first.");
            return;
        }
        if (!LauncherConfig.TryParsePorts(apiPort.Text, llamaPort.Text, out var api, out var llama))
        {
            ShowWindow();
            Warn("Ports must be numbers from 1024 to 65535, and the two must be different.");
            return;
        }
        run.Enabled = false;
        try
        {
            await runner.StopAsync();
            var free = Memory.Free;
            if (ask && model.Size > free * 0.9 && MessageBox.Show(this,
                $"This model is {model.Size / GB:0.0} GB and you have {free / GB:0.0} GB of free memory. Your computer may become very slow. Run it anyway?",
                "There may not be enough memory", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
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
            RunState.Loading => "Loading model…",
            RunState.Running => $"Running: {runner.Model}\nOllama API at 127.0.0.1:{runner.OllamaPort}",
            RunState.Failed => "Failed: " + runner.Error,
            _ => "Stopped."
        };
        var busy = runner.State is RunState.Loading or RunState.Running;
        run.Text = busy ? "Apply / switch model" : "Run";
        stop.Enabled = trayStop.Enabled = busy;
        var tip = $"{Title} - {status.Text.Split('\n')[0]}";
        tray.Text = tip.Length > 120 ? tip[..120] + "…" : tip;
        chat.Enabled = runner.State == RunState.Running;
        if (runner.State == RunState.Failed && !Visible && loaded) ShowWindow();
    }

    /// <param name="manual">true bila diminta pengguna, sehingga hasilnya selalu diberitahukan.</param>
    async Task CheckForUpdates(bool manual)
    {
        try { update = await Updater.CheckAsync(); }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
        {
            if (manual) { ShowWindow(); Warn("Could not check for updates: " + e.Message); }
            return;
        }
        if (IsDisposed) return;
        updateBar.Visible = update is not null;
        if (update is null)
        {
            if (!manual) return;
            ShowWindow();
            MessageBox.Show(this, $"You have the latest version ({Updater.Current}).", Title, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        updateText.Text = $"Version {update.Version} is available. You have {Updater.Current}.";
        if (manual) ShowWindow();
        else if (notified != update.Version)
            tray.ShowBalloonTip(8000, "Update available", $"Llama Launcher {update.Version} is ready to install. Click here to update.", ToolTipIcon.Info);
        notified = update.Version;
    }

    async Task InstallUpdate()
    {
        if (update is not { } target) return;
        if (target is not { SetupUrl: { } url, Sha256: { } sha }) { Open(target.PageUrl); return; }
        updateNow.Enabled = false;
        try
        {
            var progress = new Progress<int>(p => updateText.Text = $"Downloading version {target.Version}… {p}%");
            var setup = await Updater.DownloadAsync(url, sha, Updater.DownloadDir, progress);
            if (IsDisposed) return;
            // Pertahankan pilihan autostart, dan lanjutkan model yang sedang jalan setelah update.
            var resume = runner.State is RunState.Loading or RunState.Running;
            PendingSetup = new ProcessStartInfo(setup)
            {
                UseShellExecute = true,
                Arguments = $"/SILENT /SUPPRESSMSGBOXES /NORESTART /MERGETASKS=\"{(Autostart.Enabled ? "" : "!")}autostart\" /relaunch={(resume ? "auto" : "window")}"
            };
            exiting = true;
            Close();
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            updateText.Text = $"Version {target.Version} is available. You have {Updater.Current}.";
            Warn("The update could not be downloaded: " + e.Message);
        }
        finally { updateNow.Enabled = true; }
    }

    void PickServer()
    {
        using var dialog = new OpenFileDialog { Title = "Choose llama-server.exe", Filter = "llama-server|llama-server.exe" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        config.LlamaServer = dialog.FileName;
        RefreshModels();
    }

    void PickOllama()
    {
        using var dialog = new FolderBrowserDialog { Description = "Choose the Ollama models folder (contains manifests and blobs)", UseDescriptionForTitle = true };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        var store = ModelScanner.AsOllamaStore(dialog.SelectedPath);
        if (store.Length == 0) { Warn("That folder does not contain Ollama models."); return; }
        config.OllamaStore = store;
        RefreshModels();
    }

    void AddFolder()
    {
        using var dialog = new FolderBrowserDialog { Description = "Choose a folder with .gguf files", UseDescriptionForTitle = true };
        if (dialog.ShowDialog(this) != DialogResult.OK || config.ModelDirs!.Contains(dialog.SelectedPath, StringComparer.OrdinalIgnoreCase)) return;
        config.ModelDirs!.Add(dialog.SelectedPath);
        RefreshModels();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!exiting && e.CloseReason == CloseReason.UserClosing && runner.State is RunState.Loading or RunState.Running
            && MessageBox.Show(this,
                "Closing the launcher stops the model. Minimize it instead to keep the model running. Close now?",
                Title, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
            e.Cancel = true;
        base.OnFormClosing(e);
        if (!e.Cancel) Task.Run(runner.StopAsync).Wait(TimeSpan.FromSeconds(8));
    }
}
