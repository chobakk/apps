using System.Globalization;
using ContractorApp.Core;

namespace ContractorApp.App;

static class Program
{
    /// <summary>With no argument the app runs on sample data; with an address it uses that API.</summary>
    [STAThread]
    static void Main(string[] args)
    {
        // On a Persian Windows the default culture would write Shamsi years into API dates and '/' as the decimal sign.
        CultureInfo.CurrentCulture = CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        ApplicationConfiguration.Initialize();
        Ui.Init(dark: false);

        if (args.Length == 0)
        {
            Application.Run(new MainForm(new SampleStore(DateOnly.FromDateTime(DateTime.Today)), "داده نمونه"));
            return;
        }

        // Passwords travel in the login call, so plain HTTP is accepted only for this computer.
        if (!Uri.TryCreate(args[0], UriKind.Absolute, out var address) || !(address.Scheme == "https" || address is { Scheme: "http", IsLoopback: true }))
        {
            MessageBox.Show("نشانی سرور باید با https شروع شود.", "سامانه پیمانکاران", MessageBoxButtons.OK, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button1, MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign);
            return;
        }
        var api = new ApiClient(address);
        using var login = new LoginForm(api);
        if (login.ShowDialog() == DialogResult.OK)
            Application.Run(new MainForm(api, "متصل به سرور"));
    }
}
