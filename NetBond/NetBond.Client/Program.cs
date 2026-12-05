namespace NetBond.Client;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        using var mutex = new Mutex(true, "NetBond-single-instance", out bool first);
        if (!first)
        {
            MessageBox.Show("NetBond уже запущен (посмотрите значок у часов).", "NetBond");
            return;
        }
        // if the app crashed last time with the system proxy on, put the old settings back
        SystemProxy.Restore();
        AppDomain.CurrentDomain.UnhandledException += (_, _) => SystemProxy.Restore();
        Application.ThreadException += (_, e) => MessageBox.Show(e.Exception.Message, "NetBond");
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm(startHidden: args.Contains("--tray")));
    }
}
