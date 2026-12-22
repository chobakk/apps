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
        // On a Persian Windows the default culture would write Shamsi years into API dates and '/' as the decimal sign.
        EntryGrid.Numbers = CultureInfo.CurrentCulture.NumberFormat;
        CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        ApplicationConfiguration.Initialize();
        Ui.Init(Settings.Current.Dark);

        _ = Updater.Check();

        using var login = new LoginForm();
        if (login.ShowDialog() == DialogResult.OK) Application.Run(new MainForm(login.Store!, login.Source, login.User));
    }
}
