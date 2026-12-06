namespace NetBond.Client;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        // modes used by the autonomous server (see ServerService)
        if (args.Length > 0 && args[0] == "--service") { ServerService.RunService(); return 0; }
        if (args.Length > 1 && args[0] == "--setup-server")
            return ServerService.Setup(int.Parse(args[1]), args.Length > 2 ? args[2] : "");
        if (args.Length > 0 && args[0] == "--remove-server") return ServerService.Remove();
        // the home router module (see RouterService): separate from the server, either one or both can run
        if (args.Length > 0 && args[0] == "--router") { RouterService.RunService(); return 0; }
        if (args.Length > 0 && args[0] == "--setup-router") return RouterService.Setup(args.Length > 1 ? args[1] : "");
        if (args.Length > 0 && args[0] == "--remove-router") return RouterService.Remove();

        using var mutex = new Mutex(true, "NetBond-single-instance", out bool first);
        if (!first)
        {
            MessageBox.Show("NetBond уже запущен (посмотрите значок у часов).", "NetBond");
            return 0;
        }
        // if the app crashed last time with the system proxy on, put the old settings back
        SystemProxy.Restore();
        AppDomain.CurrentDomain.UnhandledException += (_, _) => SystemProxy.Restore();
        Application.ThreadException += (_, e) => MessageBox.Show(e.Exception.Message, "NetBond");
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm(startHidden: args.Contains("--tray")));
        return 0;
    }
}
