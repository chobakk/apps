using System.Globalization;

namespace ContractorApp.App;

static class Program
{
    [STAThread]
    static void Main()
    {
        // On a Persian Windows the default culture would write Shamsi years into API dates and '/' as the decimal sign.
        CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        ApplicationConfiguration.Initialize();
        Ui.Init(dark: false);

        using var login = new LoginForm();
        if (login.ShowDialog() == DialogResult.OK) Application.Run(new MainForm(login.Store!, login.Source, login.User));
    }
}
