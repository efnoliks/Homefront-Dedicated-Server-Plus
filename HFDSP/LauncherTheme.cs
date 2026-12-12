using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

static class LauncherTheme
{
    internal static readonly Color Canvas = Color.FromArgb(15, 17, 18);
    internal static readonly Color Panel = Color.FromArgb(24, 27, 28);
    internal static readonly Color Input = Color.FromArgb(15, 18, 19);
    internal static readonly Color Button = Color.FromArgb(36, 41, 43);
    internal static readonly Color Line = Color.FromArgb(61, 68, 70);
    internal static readonly Color Text = Color.FromArgb(238, 239, 235);
    internal static readonly Color Muted = Color.FromArgb(166, 173, 174);
    internal static readonly Color Accent = Color.FromArgb(165, 34, 39);
    internal static readonly Color Highlight = Color.FromArgb(234, 84, 83);
    internal static readonly Color Selection = Color.FromArgb(106, 34, 39);
    internal static readonly Color Online = Color.FromArgb(160, 211, 170);
    internal static readonly Font BodyFont = new Font("Segoe UI", 9.5f);
    static readonly Font HeadFont = new Font("Bahnschrift SemiCondensed", 10.5f, FontStyle.Bold);
    static readonly Font ButtonFont = new Font("Segoe UI Semibold", 9f);
    static readonly Lazy<Bitmap> Banner = new Lazy<Bitmap>(LoadBanner);
    static readonly Lazy<Icon> AppIcon = new Lazy<Icon>(LoadIcon);

    internal static void Apply(Control control)
    {
        control.ForeColor = Text;
        var window = control as Form;
        if (window != null)
        {
            window.BackColor = Canvas;
            window.Icon = AppIcon.Value;
            window.HandleCreated += (sender, e) => ApplyWindowFrame(window);
            if (window.IsHandleCreated) ApplyWindowFrame(window);
        }
        else if (control is TabPage || control is TabControl) control.BackColor = Panel;
        else if (control is Button)
        {
            var button = (Button)control;
            StyleButton(button, button.BackColor == Accent);
        }
        else if (control is StatusStrip)
        {
            var strip = (StatusStrip)control;
            strip.BackColor = Input;
            strip.ForeColor = Muted;
            strip.RenderMode = ToolStripRenderMode.System;
        }
        else if (control is ListView) StyleList((ListView)control);
        else if (control is TextBoxBase || control is NumericUpDown || control is ComboBox || control is ListBox ||
            control is DateTimePicker)
        {
            control.BackColor = Input;
            var field = control as TextBoxBase;
            if (field != null) field.BorderStyle = BorderStyle.FixedSingle;
            var combo = control as ComboBox;
            if (combo != null) combo.FlatStyle = FlatStyle.Flat;
            var list = control as ListBox;
            if (list != null) list.BorderStyle = BorderStyle.FixedSingle;
        }
        else if (control is Label) control.ForeColor = Muted;
        foreach (Control child in control.Controls) Apply(child);
    }

    static void ApplyWindowFrame(Form window)
    {
        if (SystemInformation.HighContrast) return;
        const int useImmersiveDarkMode = 20, captionColor = 35, textColor = 36;
        int dark = 1;
        int caption = ColorTranslator.ToWin32(Canvas);
        int text = ColorTranslator.ToWin32(Text);
        DwmSetWindowAttribute(window.Handle, useImmersiveDarkMode, ref dark, sizeof(int));
        DwmSetWindowAttribute(window.Handle, captionColor, ref caption, sizeof(int));
        DwmSetWindowAttribute(window.Handle, textColor, ref text, sizeof(int));
    }

    [DllImport("dwmapi.dll", ExactSpelling = true)]
    static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    internal static void StyleButton(Button button, bool primary = false)
    {
        button.UseVisualStyleBackColor = false;
        button.FlatStyle = FlatStyle.Flat;
        button.Font = ButtonFont;
        button.BackColor = primary ? Accent : Button;
        button.ForeColor = Text;
        button.FlatAppearance.BorderColor = primary ? Highlight : Line;
        button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(185, 45, 50) : Color.FromArgb(50, 57, 59);
        button.FlatAppearance.MouseDownBackColor = primary ? Color.FromArgb(126, 28, 33) : Color.FromArgb(23, 27, 29);
    }

    internal static TabControl Tabs(bool main = false)
    {
        return new PanelTabs
        {
            Dock = DockStyle.Fill, Margin = Padding.Empty, Appearance = TabAppearance.Buttons,
            SizeMode = TabSizeMode.Fixed,
            ItemSize = main ? new Size(153, 41) : new Size(176, 34), Padding = new Point(4, 3)
        };
    }

    sealed class PanelTabs : TabControl
    {
        protected override void WndProc(ref Message message)
        {
            if (message.Msg == 0x14 && message.WParam != IntPtr.Zero)
            {
                using (var graphics = Graphics.FromHdc(message.WParam)) graphics.Clear(Canvas);
                message.Result = new IntPtr(1);
                return;
            }
            base.WndProc(ref message);
            if (message.Msg != 0x0F || TabCount == 0) return;
            using (var graphics = CreateGraphics()) DrawHeaders(graphics);
        }

        void DrawHeaders(Graphics graphics)
        {
            int height = GetTabRect(0).Bottom + 3;
            using (var background = new SolidBrush(Canvas)) graphics.FillRectangle(background, 0, 0, ClientSize.Width, height);
            using (var line = new Pen(Line)) graphics.DrawLine(line, 0, height - 1, ClientSize.Width, height - 1);
            for (int i = 0; i < TabCount; i++)
            {
                bool selected = i == SelectedIndex;
                Rectangle bounds = GetTabRect(i);
                bounds.Inflate(-1, -2);
                using (var fill = new SolidBrush(selected ? Color.FromArgb(47, 37, 39) : Color.FromArgb(27, 31, 33)))
                    graphics.FillRectangle(fill, bounds);
                using (var border = new Pen(selected ? Color.FromArgb(102, 57, 59) : Line))
                    graphics.DrawRectangle(border, bounds.X, bounds.Y, bounds.Width - 1, bounds.Height - 1);
                if (selected)
                    using (var rule = new SolidBrush(Highlight))
                        graphics.FillRectangle(rule, bounds.X, bounds.Bottom - 3, bounds.Width, 3);
                TextRenderer.DrawText(graphics, TabPages[i].Text.ToUpperInvariant(), HeadFont, bounds,
                    selected ? LauncherTheme.Text : Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                        TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                if (selected && Focused && ShowFocusCues)
                    ControlPaint.DrawFocusRectangle(graphics, Rectangle.Inflate(bounds, -4, -4), Muted, Canvas);
            }
        }
    }

    static void StyleList(ListView list)
    {
        list.BackColor = Input;
        list.BorderStyle = BorderStyle.FixedSingle;
        list.OwnerDraw = true;
        var rowHeight = new ImageList { ImageSize = new Size(1, 25) };
        list.SmallImageList = rowHeight;
        list.Disposed += (sender, e) => rowHeight.Dispose();
        list.ClientSizeChanged += (sender, e) => FitColumns(list);
        list.HandleCreated += (sender, e) => FitColumns(list);
        list.DrawColumnHeader += (sender, e) =>
        {
            using (var brush = new SolidBrush(Button)) e.Graphics.FillRectangle(brush, e.Bounds);
            using (var line = new Pen(Line))
            {
                e.Graphics.DrawLine(line, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
                e.Graphics.DrawLine(line, e.Bounds.Right - 1, e.Bounds.Top + 4, e.Bounds.Right - 1, e.Bounds.Bottom - 4);
            }
            var bounds = Rectangle.Inflate(e.Bounds, -9, 0);
            TextRenderer.DrawText(e.Graphics, e.Header.Text, ButtonFont, bounds, Text,
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        };
        list.DrawItem += (sender, e) =>
        {
            // Windows can request just DrawItem on hover, without any DrawSubItem calls.
            if (list.View != View.Details) { e.DrawDefault = true; return; }
            Color fill = e.Item.Selected ? Selection : e.ItemIndex % 2 == 0 ? Input : Panel;
            using (var brush = new SolidBrush(fill)) e.Graphics.FillRectangle(brush, e.Bounds);
            if (e.Item.Selected)
                using (var rule = new SolidBrush(Highlight))
                    e.Graphics.FillRectangle(rule, e.Bounds.Left, e.Bounds.Top, 3, e.Bounds.Height);
            int left = e.Bounds.Left;
            for (int i = 0; i < list.Columns.Count && i < e.Item.SubItems.Count; i++)
            {
                int width = list.Columns[i].Width;
                var cell = new Rectangle(left + 8, e.Bounds.Top, Math.Max(0, width - 16), e.Bounds.Height);
                left += width;
                if (cell.Width == 0) continue;
                TextRenderer.DrawText(e.Graphics, e.Item.SubItems[i].Text, list.Font, cell, Text,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        };
    }

    internal static void DrawChoice(DrawItemEventArgs e, string label)
    {
        bool selected = (e.State & DrawItemState.Selected) != 0;
        using (var fill = new SolidBrush(selected ? Selection : Input)) e.Graphics.FillRectangle(fill, e.Bounds);
        var bounds = Rectangle.Inflate(e.Bounds, -4, 0);
        TextRenderer.DrawText(e.Graphics, label, e.Font, bounds,
            (e.State & DrawItemState.Disabled) == 0 ? Text : Muted,
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        if (selected)
            using (var edge = new SolidBrush(Highlight)) e.Graphics.FillRectangle(edge, e.Bounds.X, e.Bounds.Y, 2, e.Bounds.Height);
        e.DrawFocusRectangle();
    }

    internal static void FitColumns(ListView list)
    {
        if (!list.IsHandleCreated || list.Columns.Count == 0) return;
        // The name column can grow as the window is resized. Keep stats and team widths predictable.
        int flexible = list.Columns.Count >= 7 ? 0 : list.Columns.Count - 1;
        int available = list.ClientSize.Width;
        for (int i = 0; i < list.Columns.Count; i++)
            if (i != flexible) available -= list.Columns[i].Width;
        int width = Math.Max(95, available);
        if (list.Columns[flexible].Width != width) list.Columns[flexible].Width = width;
    }

    internal static Control Artwork(Control corner = null) { return new BannerPanel(corner); }

    internal static bool Confirm(IWin32Window owner, string title, string message, string confirmText = "Подтвердить")
    {
        using (var dialog = new Form
        {
            Text = title, Font = BodyFont, ClientSize = new Size(480, 128),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = owner == null ? FormStartPosition.CenterScreen : FormStartPosition.CenterParent,
            MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false
        })
        {
            var messageLabel = new Label { Text = message, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(18, 8, 18, 0) };
            var actions = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.RightToLeft,
                Height = 50, Padding = new Padding(10, 4, 10, 0) };
            var yes = new LauncherButton { Text = confirmText, AutoSize = true, Height = 32, DialogResult = DialogResult.OK };
            var no = new LauncherButton { Text = "Отмена", AutoSize = true, Height = 32, DialogResult = DialogResult.Cancel };
            StyleButton(yes, true);
            actions.Controls.AddRange(new Control[] { no, yes });
            dialog.Controls.Add(messageLabel);
            dialog.Controls.Add(actions);
            dialog.AcceptButton = yes;
            dialog.CancelButton = no;
            Apply(dialog);
            LauncherText.Apply(dialog);
            return dialog.ShowDialog(owner) == DialogResult.OK;
        }
    }

    sealed class BannerPanel : Panel
    {
        readonly Control corner;

        internal BannerPanel(Control corner)
        {
            this.corner = corner;
            Dock = DockStyle.Fill;
            Margin = Padding.Empty;
            DoubleBuffered = true;
            if (corner != null) Controls.Add(corner);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (corner != null) corner.Location = new Point(Math.Max(0, ClientSize.Width - corner.Width - 18), 16);
        }

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            var area = ClientRectangle;
            if (area.Width < 1 || area.Height < 1) return;
            using (var gradient = new LinearGradientBrush(area, Color.FromArgb(23, 27, 29),
                Color.FromArgb(63, 24, 28), 4f)) e.Graphics.FillRectangle(gradient, area);
            float start = area.Width * 0.62f;
            using (var band = new SolidBrush(Color.FromArgb(34, 61, 70, 72)))
                e.Graphics.FillPolygon(band, new[] { new PointF(start, 0), new PointF(area.Right, 0),
                    new PointF(area.Right, area.Bottom), new PointF(start - 92, area.Bottom) });
            using (var stroke = new Pen(Color.FromArgb(55, 152, 114, 110), 2f))
                for (int x = area.Width - 190; x < area.Width + 100; x += 17)
                    e.Graphics.DrawLine(stroke, x, area.Bottom, x + 84, 0);
            using (var red = new SolidBrush(Accent)) e.Graphics.FillRectangle(red, 0, area.Bottom - 3, area.Width, 3);
            using (var edge = new SolidBrush(Color.FromArgb(99, 45, 48))) e.Graphics.FillRectangle(edge, 0, 0, area.Width, 1);
            var art = Banner.Value;
            int width = Math.Min(424, area.Width - 210);
            width = Math.Min(width, (area.Height - 26) * art.Width / art.Height);
            if (width > 0)
            {
                int height = width * art.Height / art.Width;
                e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                e.Graphics.DrawImage(art, new Rectangle(24, (area.Height - height) / 2, width, height));
            }
        }
    }

    internal static Control LanguageSwitch(Action updated)
    {
        var choices = new FlowLayoutPanel { Width = 100, Height = 34, Margin = Padding.Empty,
            Padding = Padding.Empty, WrapContents = false, BackColor = Color.Transparent };
        var russian = new LauncherButton { Text = "RU", AccessibleName = "Русский", Size = new Size(46, 32), Margin = new Padding(0, 0, 4, 0) };
        var english = new LauncherButton { Text = "EN", AccessibleName = "English", Size = new Size(46, 32), Margin = Padding.Empty };
        Action style = () =>
        {
            StyleButton(russian, !LauncherText.IsEnglish);
            StyleButton(english, LauncherText.IsEnglish);
        };
        Action<bool> select = value =>
        {
            if (value == LauncherText.IsEnglish) return;
            bool saved = LauncherText.Change(value);
            style();
            updated();
            if (!saved) MessageBox.Show(choices.FindForm(), LauncherText.T(
                "Выбранный язык действует до закрытия окна. Файл настроек недоступен для записи."),
                "HFDSP", MessageBoxButtons.OK, MessageBoxIcon.Information);
        };
        russian.Click += (sender, e) => select(false);
        english.Click += (sender, e) => select(true);
        style();
        choices.Controls.AddRange(new Control[] { russian, english });
        return choices;
    }

    static Bitmap LoadBanner()
    {
        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("HFDSP.Banner.png"))
        using (var image = Image.FromStream(stream)) return new Bitmap(image);
    }

    static Icon LoadIcon()
    {
        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("HFDSP.Launcher.ico"))
        using (var icon = new Icon(stream, new Size(32, 32))) return (Icon)icon.Clone();
    }
}

sealed class LauncherButton : Button
{
    protected override void OnPaint(PaintEventArgs e)
    {
        if (Enabled) { base.OnPaint(e); return; }
        e.Graphics.Clear(Color.FromArgb(30, 34, 36));
        using (var edge = new Pen(Color.FromArgb(47, 52, 54)))
            e.Graphics.DrawRectangle(edge, 0, 0, Width - 1, Height - 1);
        TextRenderer.DrawText(e.Graphics, Text, Font, ClientRectangle, Color.FromArgb(152, 159, 159),
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
    }
}

sealed class LauncherComboBox : ComboBox
{
    internal LauncherComboBox() { DrawMode = DrawMode.OwnerDrawFixed; }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        LauncherTheme.DrawChoice(e, e.Index >= 0 ? GetItemText(Items[e.Index]) : Text);
    }

    protected override void WndProc(ref Message message)
    {
        base.WndProc(ref message);
        if (message.Msg != 0x0F || Width < 22 || Height < 8) return;
        using (var graphics = CreateGraphics())
        {
            int button = Math.Max(17, SystemInformation.VerticalScrollBarWidth);
            var bounds = new Rectangle(Width - button - 1, 1, button, Height - 2);
            using (var fill = new SolidBrush(LauncherTheme.Button)) graphics.FillRectangle(fill, bounds);
            using (var edge = new Pen(LauncherTheme.Line))
            {
                graphics.DrawRectangle(edge, 0, 0, Width - 1, Height - 1);
                graphics.DrawLine(edge, bounds.X, 1, bounds.X, bounds.Bottom);
            }
            int x = bounds.Left + bounds.Width / 2, y = bounds.Top + bounds.Height / 2;
            using (var arrow = new SolidBrush(LauncherTheme.Muted))
                graphics.FillPolygon(arrow, new[] { new Point(x - 4, y - 2), new Point(x + 4, y - 2), new Point(x, y + 3) });
        }
    }
}

sealed class LauncherListBox : ListBox
{
    internal LauncherListBox() { DrawMode = DrawMode.OwnerDrawFixed; }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        LauncherTheme.DrawChoice(e, e.Index >= 0 ? GetItemText(Items[e.Index]) : "");
    }
}

class LauncherInput : TextBox
{
    protected override void WndProc(ref Message message)
    {
        int kind = message.Msg;
        base.WndProc(ref message);
        if (kind == 0x0F && Focused && SelectionLength > 0 && !SystemInformation.HighContrast)
        {
            const TextFormatFlags format = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
            Point start = GetPositionFromCharIndex(SelectionStart);
            Point next = GetPositionFromCharIndex(SelectionStart + SelectionLength);
            string value = SelectedText;
            using (var graphics = CreateGraphics())
            {
                int width = SelectionStart + SelectionLength < TextLength && next.X > start.X ?
                    next.X - start.X : TextRenderer.MeasureText(graphics, value, Font, Size.Empty, format).Width;
                var area = new Rectangle(start.X, start.Y, width, Font.Height + 1);
                graphics.SetClip(ClientRectangle);
                using (var fill = new SolidBrush(LauncherTheme.Selection)) graphics.FillRectangle(fill, area);
                TextRenderer.DrawText(graphics, value, Font, area.Location, LauncherTheme.Text, format);
            }
        }
        else if (kind == 0x100 || kind == 0x101 || kind == 0x202 ||
            (kind == 0x200 && (message.WParam.ToInt32() & 1) != 0) || kind == 0xB1)
            Invalidate();
    }
}

sealed class LauncherCheckBox : CheckBox
{
    internal LauncherCheckBox()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.Opaque, true);
        FlatStyle = FlatStyle.Flat;
    }

    public override Size GetPreferredSize(Size proposedSize)
    {
        if (Text.Length == 0) return new Size(24, 24);
        var text = TextRenderer.MeasureText(Text, Font);
        return new Size(text.Width + 27, Math.Max(24, text.Height + 4));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent == null ? LauncherTheme.Panel : Parent.BackColor);
        var box = new Rectangle(3, (Height - 15) / 2, 15, 15);
        using (var fill = new SolidBrush(Checked && Enabled ? LauncherTheme.Accent : LauncherTheme.Input))
            e.Graphics.FillRectangle(fill, box);
        using (var border = new Pen(Checked && Enabled ? LauncherTheme.Highlight : LauncherTheme.Line))
            e.Graphics.DrawRectangle(border, box);
        if (Checked)
            using (var tick = new Pen(Enabled ? LauncherTheme.Text : LauncherTheme.Muted, 2f))
                e.Graphics.DrawLines(tick, new[] { new Point(box.X + 3, box.Y + 7),
                    new Point(box.X + 6, box.Y + 10), new Point(box.X + 12, box.Y + 4) });
        if (Text.Length != 0)
            TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(24, 0, Math.Max(0, Width - 24), Height),
                Enabled ? LauncherTheme.Text : LauncherTheme.Muted,
                TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(e.Graphics, Rectangle.Inflate(box, 2, 2));
    }
}
