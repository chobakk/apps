using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace ContractorApp.App;

/// <summary>The one place for colours, type sizes and spacing.</summary>
static class Ui
{
    static readonly PrivateFontCollection Fonts = new();
    static float _scale = 1;

    public static bool Dark { get; private set; }
    public static Color Chrome, Page, Head, Line, Edge, Ink, Mute, Accent, OnAccent, Pick, Hover, Bad, BadPage;
    public static Font Body = null!, Bold = null!, Heading = null!;

    public static void Init(bool dark)
    {
        foreach (var file in new[] { "Vazirmatn-Regular.ttf", "Vazirmatn-Bold.ttf" })
            Fonts.AddFontFile(Path.Combine(AppContext.BaseDirectory, "Fonts", file));
        using (var g = Graphics.FromHwnd(0)) _scale = g.DpiX / 96;
        Body = new Font(Fonts.Families[0], 9.75f);
        Bold = new Font(Fonts.Families[0], 9.75f, FontStyle.Bold);
        Heading = new Font(Fonts.Families[0], 13.5f, FontStyle.Bold);
        SetTheme(dark);
    }

    public static void SetTheme(bool dark)
    {
        Dark = dark;
        Color C(int light, int night) => Color.FromArgb(unchecked((int)0xFF000000) | (dark ? night : light));
        Chrome = C(0xFAFAFA, 0x1C1C1C); Page = C(0xFFFFFF, 0x242424); Head = C(0xF7F7F6, 0x2B2B2B); Hover = C(0xECEDEC, 0x303030);
        Line = C(0xDCDCDA, 0x3A3A3A); Edge = C(0x8D8D8B, 0x757575); Ink = C(0x1D1D1C, 0xECECEC); Mute = C(0x5F5F5D, 0xA8A8A8);
        Accent = C(0x0B5A66, 0x5CB8C4); OnAccent = C(0xFFFFFF, 0x102226); Pick = C(0xE3EEF0, 0x22383C);
        Bad = C(0xA4262C, 0xF1948F); BadPage = C(0xFBECEB, 0x402625);
    }

    public static int S(int px) => (int)Math.Round(px * _scale);

    public static bool Confirm(IWin32Window owner, string text) => MessageBox.Show(owner, text, "سامانه پیمانکاران",
        MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2, MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign) == DialogResult.Yes;

    public static int TextWidth(string text, Font font) => TextRenderer.MeasureText(text, font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width;

    public static void Text(Graphics g, string text, Font font, Rectangle r, Color color, TextFormatFlags align = TextFormatFlags.HorizontalCenter) =>
        TextRenderer.DrawText(g, text, font, r, color, align | TextFormatFlags.RightToLeft | TextFormatFlags.VerticalCenter
            | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);

    public static void Box(Graphics g, Size size, Color fill, Color border)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = new GraphicsPath();
        path.AddRoundedRectangle(new RectangleF(0.5f, 0.5f, size.Width - 2, size.Height - 2), new SizeF(S(8), S(8)));
        using var brush = new SolidBrush(fill);
        using var pen = new Pen(border);
        g.FillPath(brush, path);
        g.DrawPath(pen, path);
    }

    /// <summary>A one-pixel rule along one side of a panel.</summary>
    public static T Ruled<T>(T panel, DockStyle side) where T : Control
    {
        // Keeps docked children off the rule.
        var pad = panel.Padding;
        panel.Padding = new Padding(side == DockStyle.Left ? pad.Left + 1 : pad.Left, side == DockStyle.Top ? pad.Top + 1 : pad.Top, pad.Right, side == DockStyle.Bottom ? pad.Bottom + 1 : pad.Bottom);
        panel.Paint += (_, e) =>
        {
            using var pen = new Pen(Line);
            var (w, h) = (panel.Width - 1, panel.Height - 1);
            if (side == DockStyle.Left) e.Graphics.DrawLine(pen, 0, 0, 0, h);
            else if (side == DockStyle.Top) e.Graphics.DrawLine(pen, 0, 0, w, 0);
            else e.Graphics.DrawLine(pen, 0, h, w, h);
        };
        panel.Resize += (_, _) => panel.Invalidate();
        return panel;
    }
}

enum Look { Plain, Primary, Quiet }

class ActionButton : Button
{
    readonly Look _look;
    bool _hover;

    public ActionButton(string text, Look look = Look.Plain)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        // Any other style is handed to Windows to draw in dark mode.
        (FlatStyle, _look, Text) = (FlatStyle.Flat, look, text);
        Size = new Size(Ui.TextWidth(text, Ui.Bold) + Ui.S(look == Look.Quiet ? 16 : 28), Ui.S(32));
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var surface = Parent!.BackColor;
        var (fill, border, ink) = (_look, Enabled, _hover) switch
        {
            (Look.Quiet, true, true) => (Ui.Hover, Ui.Hover, Ui.Ink),
            (Look.Quiet, _, _) => (surface, surface, Enabled ? Ui.Ink : Ui.Edge),
            (_, false, _) => (Ui.Head, Ui.Line, Ui.Edge),
            (Look.Primary, _, true) => (ControlPaint.Light(Ui.Accent, 0.15f), Ui.Accent, Ui.OnAccent),
            (Look.Primary, _, _) => (Ui.Accent, Ui.Accent, Ui.OnAccent),
            _ => (_hover ? Ui.Hover : Ui.Page, Ui.Line, Ui.Ink),
        };
        e.Graphics.Clear(surface);
        Ui.Box(e.Graphics, Size, fill, border);
        if (Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(ClientRectangle, -Ui.S(3), -Ui.S(3)), ink, fill);
        Ui.Text(e.Graphics, Text, _look == Look.Primary && Enabled ? Ui.Bold : Ui.Body, ClientRectangle, ink);
    }
}

/// <summary>Underlined tab. A RadioButton, so arrow keys and screen readers work.</summary>
class TabButton : RadioButton
{
    readonly string _caption;
    bool _hover;

    public TabButton(string caption)
    {
        (Appearance, FlatStyle) = (Appearance.Button, FlatStyle.Flat);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        _caption = caption;
        Margin = Padding.Empty;
        SetCount("");
    }

    public void SetCount(string count)
    {
        Text = $"{_caption} {count}".Trim();
        Size = new Size(Ui.TextWidth(Text, Ui.Bold) + Ui.S(24), Ui.S(41));
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent!.BackColor);
        using var accent = new SolidBrush(Ui.Accent);
        if (Checked) e.Graphics.FillRectangle(accent, 0, Height - Ui.S(2), Width, Ui.S(2));
        if (Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(ClientRectangle, -Ui.S(4), -Ui.S(6)), Ui.Ink, Parent.BackColor);
        Ui.Text(e.Graphics, Text, Checked ? Ui.Bold : Ui.Body, ClientRectangle, Checked || _hover ? Ui.Ink : Ui.Mute);
    }
}

/// <summary>Border around a native text box or list, with hover, focus and error states.</summary>
class Field : Panel
{
    readonly Control _input;
    bool _invalid;

    public Field(Control input)
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        (_input, BackColor) = (input, Ui.Page);
        (input.BackColor, input.ForeColor, input.Font) = (Ui.Page, Ui.Ink, Ui.Body);
        Controls.Add(input);
        input.GotFocus += (_, _) => Invalidate();
        input.LostFocus += (_, _) => Invalidate();
        input.MouseEnter += (_, _) => Invalidate();
        input.MouseLeave += (_, _) => Invalidate();
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool Invalid { get => _invalid; set { _invalid = value; Invalidate(); } }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (_input is TextBox { Multiline: true }) _input.SetBounds(Ui.S(9), Ui.S(8), Width - Ui.S(18), Height - Ui.S(16));
        else if (_input is ComboBox) _input.SetBounds(Ui.S(2), (Height - _input.Height) / 2, Width - Ui.S(5), _input.Height);
        else _input.SetBounds(Ui.S(9), (Height - _input.PreferredSize.Height) / 2, Width - Ui.S(18), _input.PreferredSize.Height);
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent!.BackColor);
        var over = ClientRectangle.Contains(PointToClient(MousePosition));
        Ui.Box(e.Graphics, Size, Ui.Page, _invalid ? Ui.Bad : _input.Focused ? Ui.Accent : over ? Ui.Edge : Ui.Line);
    }
}
