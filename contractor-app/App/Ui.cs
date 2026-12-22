using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace ContractorApp.App;

/// <summary>The one place for colours, type sizes and spacing.</summary>
static class Ui
{
    static readonly PrivateFontCollection Fonts = new();
    static float _scale = 1;

    public static readonly Icon AppIcon = new(typeof(Ui), "app.ico");

    public static bool Dark { get; private set; }
    /// <summary>Chrome is the background, Page a card on it, Nav the dark side bar, which stays dark in both themes.</summary>
    public static Color Chrome, Page, Head, Line, Edge, Ink, Mute, Accent, OnAccent, Strong, Pick, Hover, Bad, BadPage, Good, GoodPage, Warm, WarmPage, Cool, CoolPage, Nav, NavHigh, NavInk, NavMute;
    public static Font Small = null!, Body = null!, Bold = null!, Heading = null!, Title = null!, Figure = null!;

    public static void Init(bool dark)
    {
        foreach (var file in new[] { "Vazirmatn-Regular.ttf", "Vazirmatn-Bold.ttf" })
            Fonts.AddFontFile(Path.Combine(AppContext.BaseDirectory, "Fonts", file));
        using (var g = Graphics.FromHwnd(0)) _scale = g.DpiX / 96;
        Body = new Font(Fonts.Families[0], 9.75f);
        Bold = new Font(Fonts.Families[0], 9.75f, FontStyle.Bold);
        Small = new Font(Fonts.Families[0], 8.5f);
        Heading = new Font(Fonts.Families[0], 12f, FontStyle.Bold);
        Title = new Font(Fonts.Families[0], 17f, FontStyle.Bold);
        Figure = new Font(Fonts.Families[0], 19f, FontStyle.Bold);
        SetTheme(dark);
    }

    public static void SetTheme(bool dark)
    {
        Dark = dark;
        Application.SetColorMode(dark ? SystemColorMode.Dark : SystemColorMode.Classic);
        Color C(int light, int night) => Color.FromArgb(unchecked((int)0xFF000000) | (dark ? night : light));
        Chrome = C(0xF4F2ED, 0x0F151E); Page = C(0xFFFFFF, 0x1A2432); Head = C(0xFAF8F4, 0x1F2A3A); Hover = C(0xF4F2ED, 0x2A384B);
        Line = C(0xE2DED5, 0x324055); Edge = C(0xA59F92, 0x6B7B90); Ink = C(0x1B2330, 0xECE9E2); Mute = C(0x5B6472, 0xA3AEBC);
        Accent = C(0xF2A93B, 0xF2A93B); OnAccent = C(0x16202E, 0x16202E); Strong = C(0xE0892B, 0xF2A93B); Pick = C(0xFDF0DC, 0x3B3423);
        Bad = C(0x8A2A17, 0xF1A08F); BadPage = C(0xFBE8E4, 0x432A26); Good = C(0x1E5A32, 0x9FD9B0); GoodPage = C(0xE3F3E8, 0x1E3A2A);
        Warm = C(0x7A4A0B, 0xF5C880); WarmPage = C(0xFDF0DC, 0x3B3423); Cool = C(0x1D3F63, 0xA9C6E6); CoolPage = C(0xEAF0F7, 0x24374D);
        Nav = C(0x16202E, 0x0A0F16); NavHigh = C(0x243246, 0x1F2B3C); NavInk = C(0xF3F1EC, 0xECE9E2); NavMute = C(0x9AA6B5, 0x9AA6B5);
    }

    public static int S(int px) => (int)Math.Round(px * _scale);

    public static bool Confirm(IWin32Window owner, string text) => MessageBox.Show(owner, text, "سامانه پیمانکاران",
        MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2, MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign) == DialogResult.Yes;

    public static int TextWidth(string text, Font font) => TextRenderer.MeasureText(text, font, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width;

    public static void Text(Graphics g, string text, Font font, Rectangle r, Color color, TextFormatFlags align = TextFormatFlags.HorizontalCenter) =>
        TextRenderer.DrawText(g, text, font, r, color, align | TextFormatFlags.RightToLeft | TextFormatFlags.VerticalCenter
            | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);

    public static void Box(Graphics g, Size size, Color fill, Color border, int corner = 16) => Box(g, new Rectangle(Point.Empty, size), fill, border, corner);

    /// <summary>A rounded box; corner is the width of the round part, never more than the height.</summary>
    public static void Box(Graphics g, Rectangle r, Color fill, Color border, int corner = 16)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = new GraphicsPath();
        var round = Math.Min(S(corner), r.Height - 2);
        path.AddRoundedRectangle(new RectangleF(r.X + 0.5f, r.Y + 0.5f, r.Width - 2, r.Height - 2), new SizeF(round, round));
        using var brush = new SolidBrush(fill);
        using var pen = new Pen(border);
        g.FillPath(brush, path);
        g.DrawPath(pen, path);
    }

    public static void DrawLogo(Graphics g, Rectangle r)
    {
        Box(g, r, Accent, Accent, 20);
        using var pen = new Pen(OnAccent, r.Width * 0.065f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round };
        PointF P(float x, float y) => new(r.X + r.Width * x / 40, r.Y + r.Height * y / 40);
        g.DrawLines(pen, [P(8, 28), P(20, 12), P(32, 28), P(8, 28)]);
        g.DrawLine(pen, P(12, 28), P(12, 23));
        g.DrawLine(pen, P(28, 28), P(28, 23));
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

    /// <summary>True when both hold the same data.</summary>
    public static bool Same<T>(T a, T b) => JsonSerializer.Serialize(a) == JsonSerializer.Serialize(b);

    [DllImport("user32.dll")]
    static extern nint SendMessage(nint window, int message, nint wParam, nint lParam);

    [DllImport("user32.dll")]
    static extern bool RedrawWindow(nint window, nint area, nint region, int flags);

    /// <summary>Off keeps the old picture on the screen while the controls inside are replaced; on paints the new ones in one go.</summary>
    public static void Redraw(Control area, bool on)
    {
        const int SetRedraw = 0x0B, InvalidateEraseAllChildrenNow = 0x185, AllChildrenNow = 0x180;
        if (area.IsDisposed || !area.IsHandleCreated) return;
        // A repaint still waiting, as after a return from another window, would clear the area while it stands still.
        if (!on && area.FindForm() is { IsHandleCreated: true } form) RedrawWindow(form.Handle, 0, 0, AllChildrenNow);
        SendMessage(area.Handle, SetRedraw, on ? 1 : 0, 0);
        if (on) RedrawWindow(area.Handle, 0, 0, InvalidateEraseAllChildrenNow);
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(nint window, int attribute, in int value, int size);

    /// <summary>Keeps a new window out of sight until it is filled and painted, so it appears once and whole. A slow server shows it after three seconds anyway. The task ends when the window is in sight.</summary>
    public static Task ShowWhole(Form form, Func<Task> fill)
    {
        const int Cloak = 13, AllChildrenNow = 0x180;
        var shown = new TaskCompletionSource();
        void Hide(int hidden) => DwmSetWindowAttribute(form.Handle, Cloak, hidden, sizeof(int));
        form.HandleCreated += (_, _) => { if (!shown.Task.IsCompleted) Hide(1); };
        form.Shown += async (_, _) =>
        {
            var work = fill();
            await Task.WhenAny(work, Task.Delay(3000));
            if (form.IsHandleCreated)
            {
                RedrawWindow(form.Handle, 0, 0, AllChildrenNow);
                Hide(0);
            }
            shown.SetResult();
            await work;
        };
        return shown.Task;
    }

    /// <summary>Waits for the data, but a slow server must not leave the old picture on the screen for long.</summary>
    public static Task Briefly(Task load) => Task.WhenAny(load, Task.Delay(400));
}

/// <summary>One line of a right-click menu, grey without Run.</summary>
record Act(string Text, Action? Run, string Keys = "");

/// <summary>The right-click menu in the colours of the app. Text boxes get theirs by having Menu as their own; tables show it themselves.</summary>
static class RightClick
{
    public static readonly ContextMenuStrip Menu = new() { ShowImageMargin = false, RightToLeft = RightToLeft.Yes, Renderer = new Painter() };

    static RightClick() => Menu.Opening += (_, e) =>
    {
        if (Menu.SourceControl is not TextBoxBase box) return;
        box.Focus();
        Fill(box, Acts(box));
        // It was empty, and an empty menu does not open.
        e.Cancel = false;
    };

    public static void Show(Control owner, Point at, IEnumerable<Act?> acts)
    {
        Fill(owner, acts);
        Menu.Show(owner, at);
    }

    static void Fill(Control owner, IEnumerable<Act?> acts)
    {
        foreach (var old in Menu.Items.Cast<ToolStripItem>().ToList()) old.Dispose();
        Menu.Font = Ui.Body;
        foreach (var act in acts)
        {
            if (act == null)
            {
                Menu.Items.Add(new ToolStripSeparator());
                continue;
            }
            var item = new ToolStripMenuItem(act.Text) { Enabled = act.Run != null, ShortcutKeyDisplayString = act.Keys, Padding = new Padding(0, Ui.S(4), 0, Ui.S(4)) };
            // After the menu has closed, since some of these replace the table it belongs to.
            item.Click += (_, _) => owner.BeginInvoke(act.Run!);
            Menu.Items.Add(item);
        }
    }

    static IEnumerable<Act?> Acts(TextBoxBase box)
    {
        var (some, secret) = (box.SelectionLength > 0, box is TextBox { UseSystemPasswordChar: true });
        var copy = new Act("کپی", some && !secret ? box.Copy : null, "Ctrl+C");
        var all = new Act("انتخاب همه", box.TextLength > 0 ? box.SelectAll : null, "Ctrl+A");
        return box.ReadOnly ? [copy, all] :
        [
            new("برگرداندن", box.CanUndo ? box.Undo : null, "Ctrl+Z"), null,
            new("برش", some && !secret ? box.Cut : null, "Ctrl+X"), copy,
            new("چسباندن", () => { if ((box as IDataGridViewEditingControl)?.EditingControlDataGridView is not EntryGrid grid || !grid.PasteBlock()) box.Paste(); }, "Ctrl+V"),
            // Unlike setting SelectedText, this can be undone.
            new("پاک کردن", some ? () => (box as TextBox)?.Paste("") : null, "Delete"), null, all,
        ];
    }

    class Painter() : ToolStripProfessionalRenderer(new Colors())
    {
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Ui.Ink : Ui.Edge;
            base.OnRenderItemText(e);
        }
    }

    class Colors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Ui.Page;
        public override Color MenuBorder => Ui.Edge;
        public override Color MenuItemBorder => Ui.Hover;
        public override Color MenuItemSelected => Ui.Hover;
        public override Color SeparatorDark => Ui.Line;
        public override Color SeparatorLight => Ui.Page;
    }
}

/// <summary>White rounded panel that holds a part of a screen.</summary>
class Card : Panel
{
    public Card()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Ui.Page;
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent!.BackColor);
        Ui.Box(e.Graphics, Size, BackColor, BackColor == Ui.Page ? Ui.Line : BackColor, 26);
    }
}

/// <summary>Draws itself with the given code. Text is what a screen reader says.</summary>
class Drawing : Control
{
    readonly Action<Graphics, Rectangle> _draw;

    public Drawing(Action<Graphics, Rectangle> draw)
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        SetStyle(ControlStyles.Selectable, false);
        (_draw, AccessibleRole) = (draw, AccessibleRole.StaticText);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(BackColor);
        _draw(e.Graphics, ClientRectangle);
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
        Size = new Size(Ui.TextWidth(text, Ui.Bold) + Ui.S(look == Look.Quiet ? 18 : 32), Ui.S(36));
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
            (Look.Primary, _, true) => (Ui.Strong, Ui.Strong, Ui.OnAccent),
            (Look.Primary, _, _) => (Ui.Accent, Ui.Accent, Ui.OnAccent),
            _ => (_hover ? Ui.Hover : Ui.Page, Ui.Line, Ui.Ink),
        };
        e.Graphics.Clear(surface);
        Ui.Box(e.Graphics, Size, fill, border, 20);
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
        using var accent = new SolidBrush(Ui.Strong);
        if (Checked) e.Graphics.FillRectangle(accent, 0, Height - Ui.S(3), Width, Ui.S(3));
        if (Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(ClientRectangle, -Ui.S(4), -Ui.S(6)), Ui.Ink, Parent.BackColor);
        Ui.Text(e.Graphics, Text, Checked ? Ui.Bold : Ui.Body, ClientRectangle, Checked || _hover ? Ui.Ink : Ui.Mute);
    }
}

/// <summary>One entry of the dark side bar, or of a list of choices on a card.</summary>
class NavButton : RadioButton
{
    // Asked at every paint: the side bar stays, and a missed leave message would keep a flag set.
    bool Hover => ClientRectangle.Contains(PointToClient(MousePosition));

    public NavButton(string text)
    {
        (Appearance, FlatStyle, Text, Margin) = (Appearance.Button, FlatStyle.Flat, text, new Padding(0, 0, 0, Ui.S(4)));
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var (surface, dark) = (Parent!.BackColor, Parent.BackColor == Ui.Nav);
        e.Graphics.Clear(surface);
        var fill = Checked ? dark ? Ui.NavHigh : Ui.Pick : surface;
        if (Checked) Ui.Box(e.Graphics, Size, fill, fill, 20);
        using var mark = new SolidBrush(Ui.Accent);
        if (Checked) e.Graphics.FillRectangle(mark, Width - Ui.S(14), Height / 2 - Ui.S(8), Ui.S(3), Ui.S(16));
        var ink = dark ? Checked || Hover ? Ui.NavInk : Ui.NavMute : Checked || Hover ? Ui.Ink : Ui.Mute;
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(ClientRectangle, -Ui.S(4), -Ui.S(4)), ink, fill);
        Ui.Text(e.Graphics, Text, Checked ? Ui.Bold : Ui.Body, new Rectangle(Ui.S(8), 0, Width - Ui.S(30), Height), ink, TextFormatFlags.Right);
    }
}

/// <summary>A quiet command on the dark side bar.</summary>
class NavLink : Button
{
    public NavLink()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        (FlatStyle, Margin) = (FlatStyle.Flat, Padding.Empty);
        MouseEnter += (_, _) => Invalidate();
        MouseLeave += (_, _) => Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent!.BackColor);
        var over = ClientRectangle.Contains(PointToClient(MousePosition));
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(e.Graphics, ClientRectangle, Ui.NavInk, Parent.BackColor);
        Ui.Text(e.Graphics, Text, Ui.Body, ClientRectangle, over ? Ui.Accent : Ui.NavInk, TextFormatFlags.Right);
    }
}

/// <summary>Rounded choice with a small drawn weather sign.</summary>
class WeatherButton : RadioButton
{
    readonly int _sign;
    bool _hover;

    public WeatherButton(string text, int sign)
    {
        (Appearance, FlatStyle, Text, _sign, Margin) = (Appearance.Button, FlatStyle.Flat, text, sign, new Padding(0, 0, Ui.S(8), 0));
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        Size = new Size(Ui.TextWidth(text, Ui.Body) + Ui.S(52), Ui.S(36));
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent!.BackColor);
        var (fill, ink) = Checked ? (Ui.Dark ? Ui.Accent : Ui.Nav, Ui.Dark ? Ui.OnAccent : Ui.NavInk) : (_hover ? Ui.Hover : Ui.Page, Enabled ? Ui.Ink : Ui.Edge);
        Ui.Box(g, Size, fill, Checked ? fill : Ui.Line, 20);
        Ui.Text(g, Text, Ui.Body, new Rectangle(Ui.S(6), 0, Width - Ui.S(40), Height), ink);
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(g, Rectangle.Inflate(ClientRectangle, -Ui.S(3), -Ui.S(3)), ink, fill);

        // Signs are drawn on a 24 x 24 field, like the design they come from.
        var scale = Ui.S(18) / 24f;
        g.TranslateTransform(Width - Ui.S(32), (Height - Ui.S(18)) / 2f);
        g.ScaleTransform(scale, scale);
        using var pen = new Pen(ink, 2) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        void Cloud(float y)
        {
            using var path = new GraphicsPath();
            path.AddArc(3.5f, 11 + y, 7, 7, 90, 180);
            path.AddArc(6, 4 + y, 11, 11, 190, 150);
            path.AddArc(13, 10 + y, 8, 8, 280, 170);
            path.CloseFigure();
            g.DrawPath(pen, path);
        }
        switch (_sign)
        {
            case 0:
                g.DrawEllipse(pen, 8, 8, 8, 8);
                for (var i = 0; i < 8; i++)
                    if (Math.SinCos(i * Math.PI / 4) is var (y, x)) g.DrawLine(pen, 12 + 7.5f * (float)x, 12 + 7.5f * (float)y, 12 + 10 * (float)x, 12 + 10 * (float)y);
                break;
            case 1: Cloud(0); break;
            case 2:
                Cloud(-3);
                for (var x = 8; x <= 16; x += 4) g.DrawLine(pen, x, 18.5f, x - 1, 21.5f);
                break;
            case 3:
                for (var i = 0; i < 3; i++)
                    if (Math.SinCos(Math.PI / 2 + i * Math.PI / 3) is var (y, x)) g.DrawLine(pen, 12 - 9 * (float)x, 12 - 9 * (float)y, 12 + 9 * (float)x, 12 + 9 * (float)y);
                break;
            default:
                g.DrawLines(pen, [new(3, 8), new(14, 8), new PointF(17, 5.5f), new(14, 3)]);
                g.DrawLines(pen, [new(3, 13), new(18, 13), new PointF(21, 15.5f), new(18, 18)]);
                g.DrawLine(pen, 3, 18, 11, 18);
                break;
        }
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
        if (input is TextBoxBase) input.ContextMenuStrip = RightClick.Menu;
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
        Ui.Box(e.Graphics, Size, Ui.Page, _invalid ? Ui.Bad : _input.Focused ? Ui.Strong : over ? Ui.Edge : Ui.Line);
    }
}
