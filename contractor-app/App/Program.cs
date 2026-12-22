using System.Globalization;
using Velopack;

namespace ContractorApp.App;

static class Program
{
    [STAThread]
    static void Main()
    {
        // Must come first: the installer starts the app to run its own steps, and a downloaded update is applied here.
        VelopackApp.Build().Run();
        EntryGrid.Numbers = CultureInfo.CurrentCulture.NumberFormat;
        // On a Persian Windows the default culture would write Shamsi years into API dates and '/' as the decimal sign.
        CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        ApplicationConfiguration.Initialize();
        Ui.Init(Settings.Current.Dark);

        _ = Updater.Check();

        // Signing out comes back to the login screen; closing either window ends the program.
        for (var again = true; again;)
        {
            using var login = new LoginForm();
            if (login.ShowDialog() != DialogResult.OK) return;
            using var main = new MainForm(login.Store!, login.Source, login.User);
            Application.Run(main);
            again = main.SignedOut;
        }
    }
}
