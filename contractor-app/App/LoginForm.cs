using ContractorApp.Core;
using static ContractorApp.App.Ui;

namespace ContractorApp.App;

class LoginForm : Form
{
    public LoginForm(ApiClient api)
    {
        Text = "ورود به سامانه پیمانکاران";
        (BackColor, ForeColor, Font, FormCaptionBackColor) = (Page, Ink, Body, Page);
        (RightToLeft, StartPosition, FormBorderStyle, MaximizeBox) = (RightToLeft.Yes, FormStartPosition.CenterScreen, FormBorderStyle.FixedDialog, false);
        ClientSize = new Size(S(360), S(312));

        void Place(Control c, int y, int height) { c.SetBounds(S(32), S(y), S(296), S(height)); Controls.Add(c); }
        var user = new TextBox { BorderStyle = BorderStyle.None, RightToLeft = RightToLeft.No, MaxLength = 20, AccessibleName = "نام کاربری" };
        var password = new TextBox { BorderStyle = BorderStyle.None, RightToLeft = RightToLeft.No, MaxLength = 50, UseSystemPasswordChar = true, AccessibleName = "رمز عبور" };
        var error = new Label { ForeColor = Bad };
        var enter = new ActionButton("ورود", Look.Primary);

        Place(new Label { Text = "سامانه پیمانکاران", Font = Heading }, 24, 32);
        Place(new Label { Text = "نام کاربری", ForeColor = Mute }, 70, 22);
        Place(new Field(user), 92, 34);
        Place(new Label { Text = "رمز عبور", ForeColor = Mute }, 136, 22);
        Place(new Field(password), 158, 34);
        Place(error, 200, 46);
        Place(enter, 254, 34);
        AcceptButton = enter;

        enter.Click += async (_, _) =>
        {
            (enter.Enabled, error.Text) = (false, "");
            try
            {
                await api.Login(user.Text.Trim(), password.Text);
                DialogResult = DialogResult.OK;
            }
            catch (StoreException e)
            {
                (enter.Enabled, error.Text) = (true, e.Message);
                password.Focus();
                password.SelectAll();
            }
        };
    }
}
