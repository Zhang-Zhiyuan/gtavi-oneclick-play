using System.Windows;

namespace LarpManager;

public static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        if (args is ["--probe-gyro", ..])
        {
            if (!GyroRuntime.Available) return 2;
            return args switch
            {
                [_] => GyroProbe.Run(),
                [_, "--live"] => GyroProbe.Run(live: true),
                _ => 2
            };
        }
        if (args.Length > 0 && args[0] is "--run-game" or "--run-vodka" or "--run-lmb" or "--run-tequila" or "--run-emu") return Game.RunWorker(args);
        if (args.Length > 0 && args[0] == "--apply-launcher-update") return LauncherUpdate.Apply(args);
        var app = new Application();
        try
        {
            var main = new MainWindow();
            if (args is ["--launcher-updated", var nonce, var id] && int.TryParse(id, out int helper))
                main.ContentRendered += (_, _) => LauncherUpdate.Opened(nonce, helper);
            return app.Run(main);
        }
        catch (Exception ex)
        {
            MessageBox.Show(ex.Message, "GTAVI 一键玩", MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }
    }
}
