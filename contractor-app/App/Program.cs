using System.Globalization;
using System.Runtime.InteropServices;
using Velopack;

namespace ContractorApp.App;

static class Program
{
    [DllImport("shell32.dll")]
    static extern void SHChangeNotify(int change, int flags, nint first, nint second);

    [STAThread]
    static void Main()
    {
        // Must come first: the installer starts the app to run its own steps, and a downloaded update is applied here.
        const int IconsChanged = 0x08000000, Wait = 0x1000;
        // Windows keeps showing the old icon of a program it has seen before.
        VelopackApp.Build().OnAfterUpdateFastCallback(_ => SHChangeNotify(IconsChanged, Wait, 0, 0)).Run();
        EntryGrid.Numbers = CultureInfo.CurrentCulture.NumberFormat;
        // On a Persian Windows the default culture would write Shamsi years into API dates and '/' as the decimal sign.
        CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        ApplicationConfiguration.Initialize();
        Ui.Init(Settings.Current.Dark);

        _ = Updater.Check();
        // The dialog Windows Forms would show by itself, after the crash is saved for the developer.
        Application.ThreadException += (_, e) =>
        {
            Notices.Reporter.SaveCrash(e.Exception, "window");
            using var dialog = new ThreadExceptionDialog(e.Exception);
            if (dialog.ShowDialog() == DialogResult.Abort) Environment.Exit(1);
        };
        Notices.Reporter.Start();

        // Signing out comes back to the login screen; closing either window ends the program.
        for (var again = true; again;)
        {
            if (!Notices.PassBlock(null)) return;
            using var login = new LoginForm();
            if (login.ShowDialog() != DialogResult.OK) return;
            using var main = login.Main!;
            Application.Run(main);
            again = main.SignedOut;
        }
    }
}
