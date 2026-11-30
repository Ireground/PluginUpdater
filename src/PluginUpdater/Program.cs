namespace PluginUpdater;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        // Elevated helper: PluginUpdater.exe --apply job.json result.json
        if (args.Length >= 3 && args[0] == "--apply")
            return Installer.ApplyFromFile(args[1], args[2]);

        bool background = args.Contains("--background");

        using var mutex = new Mutex(true, @"Local\PluginUpdater-Ireground", out bool first);
        using var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\PluginUpdater-Ireground-Show");
        if (!first)
        {
            if (!background) showEvent.Set(); // ask the running copy to show its window
            return 0;
        }

        Application.SetHighDpiMode(HighDpiMode.SystemAware);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        using (var g = Graphics.FromHwnd(IntPtr.Zero)) Theme.Scale = Math.Max(1f, g.DpiX / 96f);

        var st = AppState.Load();
        if (!st.FirstRunDone)
        {
            st.FirstRunDone = true;
            st.Save();
        }
        // Keep the Windows-startup entry pointing at wherever this copy is installed.
        Startup.Apply(st.StartWithWindows);

        SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
        var ctx = new UpdaterContext(st, background, showEvent);
        Application.Run(ctx);
        GC.KeepAlive(mutex);
        return 0;
    }
}

/// <summary>Runs either the window, or (when started with Windows) a quiet check that only shows a tray icon if there's something new.</summary>
class UpdaterContext : ApplicationContext
{
    readonly AppState st;
    MainForm form;
    NotifyIcon tray;
    readonly RegisteredWaitHandle waitReg;

    public UpdaterContext(AppState state, bool background, EventWaitHandle showEvent)
    {
        st = state;
        waitReg = ThreadPool.RegisterWaitForSingleObject(showEvent, (_, _) => UiPost(ShowWindow), null, -1, false);
        if (background) _ = QuietCheck();
        else ShowWindow();
    }

    readonly SynchronizationContext ui = SynchronizationContext.Current;
    void UiPost(Action a) => ui.Post(_ => a(), null);

    void ShowWindow()
    {
        if (form == null || form.IsDisposed)
        {
            form = new MainForm(st);
            form.FormClosed += (_, _) => { form = null; if (tray == null) ExitThread(); };
            form.Show();
        }
        else form.BringUp();
        if (tray != null) { tray.Visible = false; tray.Dispose(); tray = null; }
    }

    async Task QuietCheck()
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(20)); // let Windows finish starting up
            var items = await Catalog.Discover(null);
            foreach (var it in items) Catalog.Detect(it, st);
            var n = items.Count(i => !st.IsSkipped(i.Repo) && i.Status is ItemStatus.UpdateAvailable or ItemStatus.Unknown);
            if (n == 0) { if (form == null) ExitThread(); return; }
            if (form != null) return;

            tray = new NotifyIcon
            {
                Icon = PluginUpdater.MainForm.LoadIcon(),
                Text = $"PluginUpdater — {n} update{(n == 1 ? "" : "s")}",
                Visible = true,
                ContextMenuStrip = new ContextMenuStrip(),
            };
            tray.ContextMenuStrip.Items.Add("Open PluginUpdater", null, (_, _) => ShowWindow());
            tray.ContextMenuStrip.Items.Add("Not now", null, (_, _) => { tray.Visible = false; ExitThread(); });
            tray.Click += (_, e) => { if (e is MouseEventArgs m && m.Button == MouseButtons.Left) ShowWindow(); };
            tray.BalloonTipClicked += (_, _) => ShowWindow();
            var names = string.Join(", ", items.Where(i => !st.IsSkipped(i.Repo) && i.Status is ItemStatus.UpdateAvailable or ItemStatus.Unknown)
                                               .Select(i => i.DisplayName).Take(4));
            tray.ShowBalloonTip(15000, $"{n} update{(n == 1 ? "" : "s")} ready", names + (n > 4 ? "…" : ""), ToolTipIcon.Info);
        }
        catch
        {
            if (form == null) ExitThread();
        }
    }

    protected override void ExitThreadCore()
    {
        waitReg?.Unregister(null);
        if (tray != null) { tray.Visible = false; tray.Dispose(); }
        base.ExitThreadCore();
    }
}
