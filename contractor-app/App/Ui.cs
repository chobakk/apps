using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace ContractorApp.App;

/// <summary>The one place for colours, type sizes and spacing.</summary>
static class Ui
{
    static readonly PrivateFontCollection Fonts = new(), Signs = new();
    static float _scale = 1;

    public static readonly Icon AppIcon = new(typeof(Ui), "app.ico");

    public static bool Dark { get; private set; }
    /// <summary>Chrome is the background, Page a card on it, Nav the menu bar. Rim is the border of what can be clicked, Lip the lower edge of the main button.</summary>
    public static Color Chrome, Page, Head, Line, Edge, Ink, Mute, Accent, OnAccent, Strong, Pick, Hover, Bad, BadPage, Good, GoodPage, Warm, WarmPage, Cool, CoolPage, Nav, NavHigh, NavInk, NavMute, Rim, Lip;
    public static Font Small = null!, Body = null!, Bold = null!, Heading = null!, Title = null!, Figure = null!, Icons = null!, BigIcons = null!;

    public static void Init(bool dark)
    {
        foreach (var file in new[] { "Vazirmatn-Regular.ttf", "Vazirmatn-Bold.ttf" })
            Fonts.AddFontFile(Path.Combine(AppContext.BaseDirectory, "Fonts", file));
        Signs.AddFontFile(Path.Combine(AppContext.BaseDirectory, "Fonts", "lucide-subset.ttf"));
        using (var g = Graphics.FromHwnd(0)) _scale = g.DpiX / 96;
        Body = new Font(Fonts.Families[0], 9.75f);
        Bold = new Font(Fonts.Families[0], 9.75f, FontStyle.Bold);
        Small = new Font(Fonts.Families[0], 8.5f);
        Heading = new Font(Fonts.Families[0], 12f, FontStyle.Bold);
        Title = new Font(Fonts.Families[0], 17f, FontStyle.Bold);
        Figure = new Font(Fonts.Families[0], 19f, FontStyle.Bold);
        Icons = new Font(Signs.Families[0], S(17), GraphicsUnit.Pixel);
        BigIcons = new Font(Signs.Families[0], S(24), GraphicsUnit.Pixel);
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
        Nav = C(0xFFFFFF, 0x0A0F16); NavHigh = C(0xFAF8F4, 0x1F2B3C); NavInk = C(0x1B2330, 0xECE9E2); NavMute = C(0x5B6472, 0x9AA6B5);
        Rim = C(0xCBC4B5, 0x46566D); Lip = C(0xC27A1C, 0xB4771F);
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

    /// <summary>A box that stands a little above the page, on a lower edge in the colour of its border.</summary>
    public static void Raised(Graphics g, Rectangle r, Color fill, Color border, int corner)
    {
        Box(g, r, border, border, corner);
        Box(g, r with { Height = r.Height - S(2) }, fill, border, corner);
    }

    /// <summary>The ring that shows where the keyboard is.</summary>
    public static void Focus(Graphics g, Rectangle r, Color fill, Color ink) => Box(g, Rectangle.Inflate(r, -S(3), -S(3)), fill, ink, 14);

    /// <summary>The signs of the menu and the buttons by their caption, so that a command looks the same on every page. The codes are those of the Lucide font.</summary>
    static readonly Dictionary<string, char> SignOf = new()
    {
        ["گزارش روزانه"] = '\uE086', ["بانک گزارش روزانه"] = '\uE0CB', ["انبار"] = '\uE3E6', ["صورت‌وضعیت"] = '\uE5AC', ["پایپینگ"] = '\uE53E', ["مدارک"] = '\uE247', ["اطلاعات پایه"] = '\uE0AD', ["گزارش‌ها و چاپ"] = '\uE2A3',
        ["پوسته تیره"] = '\uE11E', ["پوسته روشن"] = '\uE178', ["مدیریت دسترسی"] = '\uE1FF', ["تغییر رمز عبور"] = '\uE4A3', ["خروج و تغییر کاربر"] = '\uE10E', ["درباره برنامه"] = '\uE0F9',
        ["رفتن به امروز"] = '\uE2B7', ["چاپ"] = '\uE141', ["خروجی فایل"] = '\uE32A', ["ساخت فایل"] = '\uE32A', ["ورود فایل"] = '\uE318', ["انتخاب فایل"] = '\uE247', ["خروجی اکسل"] = '\uE326', ["ورود از اکسل"] = '\uE326',
        ["لغو تغییرات"] = '\uE2A1', ["ذخیره گزارش"] = '\uE14D', ["ذخیره"] = '\uE14D', ["ارسال گزارش"] = '\uE152', ["افزودن ردیف"] = '\uE13D', ["حذف ردیف"] = '\uE18E', ["حذف"] = '\uE18E', ["ویرایش"] = '\uE1F9', ["سربرگ"] = '\uE1F9',
        ["جدیدتر"] = '\uE06F', ["قبل"] = '\uE06F', ["\u203A"] = '\uE06F', ["قدیمی‌تر"] = '\uE06E', ["بعد"] = '\uE06E', ["\u2039"] = '\uE06E', ["\u2212"] = '\uE11C', ["+"] = '\uE13D',
        ["Print Preview"] = '\uE141', ["Print Preveiw"] = '\uE141', ["Excel"] = '\uE326', ["نمایش"] = '\uE0BA', ["پیش‌نمایش"] = '\uE0BA', ["مشاهده با داده نمونه"] = '\uE0BA', ["باز کردن گزارش"] = '\uE0BA', ["جستجو"] = '\uE151', ["فهرست"] = '\uE106', ["آزمایش اتصال"] = '\uE45C', ["راه‌اندازی پایگاه داده"] = '\uE0AD', ["ورود"] = '\uE10D',
        ["افزودن فرد"] = '\uE1A2', ["تیم تازه"] = '\uE1A4', ["ساخت رمز"] = '\uE4A3', ["بارگذاری دوباره"] = '\uE145', ["بررسی به‌روزرسانی"] = '\uE145', ["انتخاب"] = '\uE06C', ["اعمال"] = '\uE06C',
    };
    public const char Again = '\uE145', Trash = '\uE18E', Calendar = '\uE2B9', People = '\uE1A4', Truck = '\uE194', Hammer = '\uE0EC', Done = '\uE07C', Empty = '\uE0F7', Find = '\uE0CB', Locked = '\uE10B';

    /// <summary>Zero for a caption without a sign.</summary>
    public static char Sign(string caption) => SignOf.GetValueOrDefault(caption);

    public static void DrawSign(Graphics g, char sign, Rectangle r, Color color, bool big = false)
    {
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        using var brush = new SolidBrush(color);
        using var center = new StringFormat(StringFormat.GenericTypographic) { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        // The letters of Vazirmatn stand a little above the middle of their line.
        g.DrawString($"{sign}", big ? BigIcons : Icons, brush, big ? r : r with { Y = r.Y - S(1) }, center);
    }

    /// <summary>What stands in the place of a table that has nothing to show.</summary>
    public static Control Nothing(string text, char sign) => new Drawing((g, r) =>
    {
        var circle = new Rectangle(r.X + (r.Width - S(64)) / 2, r.Y + (r.Height - S(110)) / 2, S(64), S(64));
        Box(g, circle, Pick, Pick, 64);
        DrawSign(g, sign, circle, Warm, true);
        Text(g, text, Body, new Rectangle(r.X, circle.Bottom + S(12), r.Width, S(30)), Mute);
    }) { Dock = DockStyle.Fill, AccessibleName = text };

    /// <summary>The front of a steel shed, drawn along the floor of the area: columns, a roof truss and the bays behind each other.</summary>
    public static void DrawShed(Graphics g, Rectangle r, Color color)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(color, S(3) / 2f);
        var (floor, eave, ridge, step) = (r.Bottom - 1, r.Y + r.Height * 0.62f, r.Y + r.Height * 0.2f, r.Width / 8f);
        float Roof(int i) => ridge + (eave - S(8) - ridge) * Math.Abs(i - 4) / 4f;
        g.DrawLine(pen, r.X, eave, r.Right, eave);
        for (var i = 0; i <= 8; i++)
        {
            var x = r.X + i * step;
            g.DrawLine(pen, x, Roof(i), x, i % 4 == 0 && i != 4 ? floor : eave);
            if (i == 8) break;
            g.DrawLine(pen, x, Roof(i), x + step, Roof(i + 1));
            g.DrawLine(pen, i < 4 ? x : x + step, eave, i < 4 ? x + step : x, Roof(i < 4 ? i + 1 : i));
        }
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

    [DllImport("user32.dll")]
    static extern bool IsWindowVisible(nint window);

    /// <summary>With Cache alone the controls inside do not cut holes in the area.</summary>
    [DllImport("user32.dll")]
    static extern nint GetDCEx(nint window, nint clip, int flags);

    [DllImport("user32.dll")]
    static extern int ReleaseDC(nint window, nint dc);

    /// <summary>Off keeps the old picture on the screen while the controls inside are replaced; on paints the new ones in one go.</summary>
    public static void Redraw(Control area, bool on)
    {
        const int SetRedraw = 0x0B, InvalidateEraseAllChildrenNow = 0x185, AllChildrenNow = 0x180;
        if (area.IsDisposed || !area.IsHandleCreated) return;
        // A repaint still waiting, as after a return from another window, would clear the area while it stands still.
        if (!on && area.FindForm() is { IsHandleCreated: true } form) RedrawWindow(form.Handle, 0, 0, AllChildrenNow);
        SendMessage(area.Handle, SetRedraw, on ? 1 : 0, 0);
        if (!on) return;
        // Windows paints the controls one after another, and on a full page the eye sees that. So a finished picture goes on the screen first, and they paint the same over it.
        if (area.Width > 0 && area.Height > 0 && IsWindowVisible(area.Handle))
        {
            using var picture = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppRgb);
            using (var g = Graphics.FromImage(picture)) Picture(area, g, Point.Empty);
            const int Cache = 2;
            var dc = GetDCEx(area.Handle, 0, Cache);
            using (var screen = Graphics.FromHdc(dc)) screen.DrawImageUnscaled(picture, 0, 0);
            ReleaseDC(area.Handle, dc);
        }
        RedrawWindow(area.Handle, 0, 0, InvalidateEraseAllChildrenNow);
    }

    /// <summary>Draws a control and those inside it, from the back to the front. DrawToBitmap leaves this order to Windows and draws every level again.</summary>
    static void Picture(Control control, Graphics g, Point at)
    {
        const int Print = 0x317, FrameClientBackground = 0x0E;
        if (control.Width <= 0 || control.Height <= 0 || !control.IsHandleCreated) return;
        using (var own = new Bitmap(control.Width, control.Height, PixelFormat.Format32bppRgb))
        {
            using (var paper = Graphics.FromImage(own))
            {
                var dc = paper.GetHdc();
                SendMessage(control.Handle, Print, dc, FrameClientBackground);
                paper.ReleaseHdc(dc);
            }
            g.DrawImageUnscaled(own, at);
        }
        for (var i = control.Controls.Count - 1; i >= 0; i--)
            if (control.Controls[i] is { Visible: true } child) Picture(child, g, new Point(at.X + child.Left, at.Y + child.Top));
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
        Ui.Raised(e.Graphics, ClientRectangle, BackColor, Ui.Line, 20);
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

/// <summary>Primary is the main command of a page, Plain stands beside it, Quiet is for the rest and lies flat.</summary>
enum Look { Plain, Primary, Quiet }

class ActionButton : Button
{
    readonly Look _look;
    readonly char _sign;
    readonly bool _signOnly;
    bool _hover, _down;

    public ActionButton(string text, Look look = Look.Plain, char sign = '\0')
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        // Any other style is handed to Windows to draw in dark mode.
        (FlatStyle, _look, Text) = (FlatStyle.Flat, look, text);
        _sign = sign == 0 ? Ui.Sign(text) : sign;
        _signOnly = _sign != 0 && text.Length == 1;
        Size = new Size(_signOnly ? Ui.S(38) : Ui.TextWidth(text, Ui.Bold) + Ui.S(_sign == 0 ? 32 : 46), Ui.S(36));
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { _down = true; base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _down = false; base.OnMouseUp(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent!.BackColor);
        var (fill, border, ink) = (_look, Enabled, _hover) switch
        {
            (_, false, _) => (Ui.Head, Ui.Line, Ui.Edge),
            (Look.Primary, _, true) => (Ui.Strong, Ui.Lip, Ui.OnAccent),
            (Look.Primary, _, _) => (Ui.Accent, Ui.Lip, Ui.OnAccent),
            (_, _, true) => (Ui.Pick, Ui.Strong, Ui.Ink),
            _ => (Ui.Page, Ui.Rim, Ui.Ink),
        };
        // Quiet ones stand side by side without a gap of their own.
        var box = _look == Look.Quiet ? Rectangle.Inflate(ClientRectangle, -Ui.S(3), -Ui.S(1)) : ClientRectangle;
        var pressed = Enabled && _hover && _down;
        if (_look != Look.Quiet && Enabled && !pressed)
        {
            Ui.Raised(g, box, fill, border, 18);
            box.Height -= Ui.S(2);
        }
        else
        {
            // Pressed, the button goes down onto its lower edge.
            if (_look != Look.Quiet) box = box with { Y = box.Y + Ui.S(2), Height = box.Height - Ui.S(2) };
            Ui.Box(g, box, fill, border, 18);
        }
        if (Focused && ShowFocusCues) Ui.Focus(g, box, fill, _look == Look.Primary ? ink : Ui.Strong);
        var font = _look == Look.Primary ? Ui.Bold : Ui.Body;
        if (_sign == 0)
        {
            Ui.Text(g, Text, font, box, ink);
            return;
        }
        var signInk = !Enabled || _look == Look.Primary ? ink : _sign == Ui.Trash ? Ui.Bad : _hover ? Ui.Warm : Ui.Mute;
        if (_signOnly)
        {
            Ui.DrawSign(g, _sign, box, signInk);
            return;
        }
        // Sign and caption are centred as one; the caption gets the free room on its far side, so it is never cut.
        var right = box.Right - Math.Max(Ui.S(5), (box.Width - Ui.TextWidth(Text, font) - Ui.S(23)) / 2);
        Ui.DrawSign(g, _sign, new Rectangle(right - Ui.S(18), box.Y, Ui.S(18), box.Height), signInk);
        Ui.Text(g, Text, font, Rectangle.FromLTRB(box.X, box.Y, right - Ui.S(23), box.Bottom), ink, TextFormatFlags.Right);
    }
}

/// <summary>Underlined tab. A RadioButton, so arrow keys and screen readers work.</summary>
class TabButton : RadioButton
{
    readonly string _caption;
    string _count = "";
    bool _hover;

    int Badge => Ui.TextWidth(_count, Ui.Small) + Ui.S(14);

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
        _count = count.Trim('(', ')');
        Size = new Size(Ui.TextWidth(_caption, Ui.Bold) + Ui.S(24) + (_count == "" ? 0 : Badge + Ui.S(6)), Ui.S(41));
        Invalidate();
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent!.BackColor);
        var (ink, mark) = (Checked || _hover ? Ui.Ink : Ui.Mute, new Rectangle(Ui.S(6), Height - Ui.S(4), Width - Ui.S(12), Ui.S(4)));
        if (Checked || _hover) Ui.Box(e.Graphics, mark, Checked ? Ui.Strong : Ui.Line, Checked ? Ui.Strong : Ui.Line, 4);
        if (Focused && ShowFocusCues) Ui.Focus(e.Graphics, new Rectangle(0, 0, Width, Height - Ui.S(3)), Parent.BackColor, Ui.Strong);
        var caption = ClientRectangle;
        if (_count != "")
        {
            var badge = new Rectangle(Ui.S(11), (Height - Ui.S(20)) / 2, Badge, Ui.S(20));
            var fill = Checked ? Ui.Pick : Ui.Hover;
            Ui.Box(e.Graphics, badge, fill, fill, 20);
            Ui.Text(e.Graphics, _count, Ui.Small, badge, Checked ? Ui.Warm : Ui.Mute);
            caption = Rectangle.FromLTRB(badge.Right, 0, Width - Ui.S(4), Height);
        }
        Ui.Text(e.Graphics, _caption, Checked ? Ui.Bold : Ui.Body, caption, ink);
    }
}

/// <summary>One entry of a list of choices on a card.</summary>
class NavButton : RadioButton
{
    // Asked at every paint: a missed leave message would keep a flag set.
    bool Hover => ClientRectangle.Contains(PointToClient(MousePosition));

    public NavButton(string text)
    {
        (Appearance, FlatStyle, Text, Margin) = (Appearance.Button, FlatStyle.Flat, text, new Padding(0, 0, 0, Ui.S(4)));
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var (surface, over, sign) = (Parent!.BackColor, Hover, Ui.Sign(Text));
        e.Graphics.Clear(surface);
        var fill = Checked ? Ui.Pick : over ? Ui.Hover : surface;
        if (Checked || over) Ui.Box(e.Graphics, Size, fill, fill, 20);
        if (Checked) Ui.Box(e.Graphics, new Rectangle(Width - Ui.S(9), Height / 2 - Ui.S(9), Ui.S(5), Ui.S(18)), Ui.Strong, Ui.Strong, 5);
        var ink = Checked || over ? Ui.Ink : Ui.Mute;
        if (Focused && ShowFocusCues) Ui.Focus(e.Graphics, ClientRectangle, fill, Ui.Strong);
        if (sign != 0) Ui.DrawSign(e.Graphics, sign, new Rectangle(Width - Ui.S(38), 0, Ui.S(20), Height), Checked ? Ui.Strong : ink);
        Ui.Text(e.Graphics, Text, Checked ? Ui.Bold : Ui.Body, new Rectangle(Ui.S(4), 0, Width - Ui.S(sign == 0 ? 26 : 52), Height), ink, TextFormatFlags.Right);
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
        var (fill, ink) = (Checked ? Ui.Pick : _hover ? Ui.Hover : Ui.Page, Checked ? Ui.Warm : Enabled ? Ui.Ink : Ui.Edge);
        Ui.Box(g, Size, fill, Checked ? Ui.Strong : Ui.Rim, 20);
        if (Focused && ShowFocusCues) Ui.Focus(g, ClientRectangle, fill, Ui.Strong);
        Ui.Text(g, Text, Ui.Body, new Rectangle(Ui.S(6), 0, Width - Ui.S(40), Height), ink);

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
        var border = _invalid ? Ui.Bad : _input.Focused ? Ui.Strong : over ? Ui.Edge : Ui.Rim;
        Ui.Box(e.Graphics, Size, Ui.Page, border);
        // A second line inside the first: the one in use has to be seen at once.
        if (_input.Focused || _invalid) Ui.Box(e.Graphics, Rectangle.Inflate(ClientRectangle, -1, -1), Ui.Page, border, 14);
    }
}
