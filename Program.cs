using System.Windows;

namespace LarpManager;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length > 0 && args[0] == "--run-game") return Game.RunWorker(args);
        var app = new Application();
        try { return app.Run(new MainWindow()); }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "GTAVI 一键玩", MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }
    }
}
