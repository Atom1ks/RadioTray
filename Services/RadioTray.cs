using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows;
using Forms = System.Windows.Forms;

namespace RadioTray;

public sealed class RadioTrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon icon;
    private readonly Forms.ContextMenuStrip menu;
    private readonly Font menuFont = new("Segoe UI", 9f);
    private readonly Icon iconImage;
    private readonly MainWindow mainWindow;
    private readonly Func<RadioPreferences> preferencesProvider;
    private readonly Forms.ToolStripMenuItem sleepTimerMenuItem;
    private bool ignoreNextLeftMouseUp;

    public RadioTrayIcon(MainWindow window, Func<RadioPreferences> getPreferences)
    {
        mainWindow = window;
        preferencesProvider = getPreferences;

        menu = new Forms.ContextMenuStrip
        {
            BackColor = Color.FromArgb(25, 28, 35),
            ForeColor = Color.FromArgb(244, 246, 248),
            Font = menuFont,
            Padding = new Forms.Padding(3),
            ShowImageMargin = false,
            ShowCheckMargin = false,
            DropShadowEnabled = true,
            Renderer = new DarkMenuRenderer()
        };
        AddMenuItem("Открыть окно", () => mainWindow.ShowFromTray());
        menu.Items.Add(new Forms.ToolStripSeparator());
        AddMenuItem("Пауза / продолжить", () => mainWindow.TogglePlayback());
        menu.Items.Add(new Forms.ToolStripSeparator());
        sleepTimerMenuItem = new Forms.ToolStripMenuItem("Таймер сна");
        foreach (var (minutes, label) in new[] { (15, "15 минут"), (30, "30 минут"), (45, "45 минут"), (60, "1 час"), (90, "1 час 30 минут") })
        {
            var item = new Forms.ToolStripMenuItem(label) { ForeColor = Color.FromArgb(244, 246, 248) };
            item.Click += (_, _) => mainWindow.StartSleepTimer(minutes);
            sleepTimerMenuItem.DropDownItems.Add(item);
        }
        sleepTimerMenuItem.DropDownItems.Add(new Forms.ToolStripSeparator());
        var cancelSleepTimer = new Forms.ToolStripMenuItem("Отменить таймер") { ForeColor = Color.FromArgb(244, 246, 248) };
        cancelSleepTimer.Click += (_, _) => mainWindow.CancelSleepTimer();
        sleepTimerMenuItem.DropDownItems.Add(cancelSleepTimer);
        menu.Items.Add(sleepTimerMenuItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        AddMenuItem("Выход", () => mainWindow.ExitApplication());
        menu.HandleCreated += (_, _) => ApplyRoundedMenuRegion();
        menu.SizeChanged += (_, _) => ApplyRoundedMenuRegion();

        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "radio.ico");
        var smallIconSize = Forms.SystemInformation.SmallIconSize;
        iconImage = File.Exists(iconPath) ? new Icon(iconPath, smallIconSize.Width, smallIconSize.Height) : (Icon)SystemIcons.Application.Clone();
        icon = new Forms.NotifyIcon { Icon = iconImage, Text = "RadioTray" };
        RefreshClickActions();
        icon.Visible = true;
        icon.MouseUp += TrayMouseUp;
        icon.MouseDoubleClick += TrayMouseDoubleClick;

    }

    private void AddMenuItem(string text, Action action)
    {
        var item = new Forms.ToolStripMenuItem(text)
        {
            ForeColor = Color.FromArgb(244, 246, 248),
            BackColor = Color.FromArgb(25, 28, 35),
            Padding = new Forms.Padding(6, 2, 8, 2),
            Margin = new Forms.Padding(2, 1, 2, 1)
        };
        item.Click += (_, _) => action();
        menu.Items.Add(item);
    }

    private void TrayMouseUp(object? sender, Forms.MouseEventArgs e)
    {
        var preferences = preferencesProvider();
        if (e.Button == Forms.MouseButtons.Left)
        {
            if (ignoreNextLeftMouseUp)
            {
                ignoreNextLeftMouseUp = false;
                return;
            }

            PerformAction(preferences.TrayLeftClickAction);
            return;
        }

        if (e.Button == Forms.MouseButtons.Right && preferences.TrayRightClickAction != "Menu")
            PerformAction(preferences.TrayRightClickAction);
        else if (e.Button == Forms.MouseButtons.Middle)
            PerformAction(preferences.TrayMiddleClickAction);
    }

    private void TrayMouseDoubleClick(object? sender, Forms.MouseEventArgs e)
    {
        if (e.Button == Forms.MouseButtons.Left)
        {
            ignoreNextLeftMouseUp = true;
            PerformAction(preferencesProvider().TrayDoubleClickAction);
        }
    }

    public void RefreshClickActions()
    {
        // Let the Windows shell open the menu for right-clicks. This avoids missed
        // first clicks that can happen when positioning a ContextMenuStrip manually.
        icon.ContextMenuStrip = preferencesProvider().TrayRightClickAction == "Menu" ? menu : null;
    }

    public void SetSleepTimerText(string? remaining)
    {
        sleepTimerMenuItem.Text = string.IsNullOrWhiteSpace(remaining) ? "Таймер сна" : $"Таймер сна · {remaining}";
    }

    private void PerformAction(string? action)
    {
        switch (action)
        {
            case "HideWindow": mainWindow.HideFromTray(); break;
            case "ShowWindow": mainWindow.ShowFromTray(); break;
            case "PauseResume": mainWindow.TogglePlayback(); break;
            case "NextStation": mainWindow.SkipStationFromTray(1); break;
            case "PreviousStation": mainWindow.SkipStationFromTray(-1); break;
            case "Menu": ShowMenu(); break;
        }
    }

    private void ShowMenu()
    {
        if (menu.Visible) return;
        menu.Show(Forms.Cursor.Position);
        menu.BringToFront();
        menu.Focus();
    }

    private void ApplyRoundedMenuRegion()
    {
        if (menu.Width <= 0 || menu.Height <= 0) return;
        using var path = RoundedRectangle(new Rectangle(0, 0, menu.Width, menu.Height), 9);
        var region = new Region(path);
        var previous = menu.Region;
        menu.Region = region;
        previous?.Dispose();
    }

    private static GraphicsPath RoundedRectangle(Rectangle bounds, int radius)
    {
        var path = new GraphicsPath();
        var diameter = Math.Min(radius * 2, Math.Min(bounds.Width, bounds.Height));
        var arc = new Rectangle(bounds.X, bounds.Y, diameter, diameter);
        path.AddArc(arc, 180, 90);
        arc.X = bounds.Right - diameter;
        path.AddArc(arc, 270, 90);
        arc.Y = bounds.Bottom - diameter;
        path.AddArc(arc, 0, 90);
        arc.X = bounds.X;
        path.AddArc(arc, 90, 90);
        path.CloseFigure();
        return path;
    }

    public void Dispose()
    {
        icon.Visible = false;
        icon.Dispose();
        menu.Dispose();
        menuFont.Dispose();
        iconImage.Dispose();
    }

    private sealed class DarkMenuColors : Forms.ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Color.FromArgb(25, 28, 35);
        public override Color MenuBorder => Color.FromArgb(54, 62, 74);
        public override Color MenuItemBorder => Color.FromArgb(77, 132, 112);
        public override Color MenuItemSelected => Color.FromArgb(38, 59, 54);
        public override Color MenuItemSelectedGradientBegin => Color.FromArgb(38, 59, 54);
        public override Color MenuItemSelectedGradientEnd => Color.FromArgb(38, 59, 54);
        public override Color MenuItemPressedGradientBegin => Color.FromArgb(38, 59, 54);
        public override Color MenuItemPressedGradientEnd => Color.FromArgb(38, 59, 54);
        public override Color ImageMarginGradientBegin => Color.FromArgb(25, 28, 35);
        public override Color ImageMarginGradientMiddle => Color.FromArgb(25, 28, 35);
        public override Color ImageMarginGradientEnd => Color.FromArgb(25, 28, 35);
        public override Color SeparatorDark => Color.FromArgb(57, 64, 75);
        public override Color SeparatorLight => Color.FromArgb(25, 28, 35);
    }

    private sealed class DarkMenuRenderer : Forms.ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new DarkMenuColors()) { }

        protected override void OnRenderToolStripBackground(Forms.ToolStripRenderEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var bounds = new Rectangle(0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
            using var brush = new LinearGradientBrush(bounds, Color.FromArgb(30, 34, 42), Color.FromArgb(20, 23, 30), 90f);
            using var path = RoundedRectangle(bounds, 10);
            e.Graphics.FillPath(brush, path);
        }

        protected override void OnRenderMenuItemBackground(Forms.ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var bounds = new Rectangle(2, 1, Math.Max(1, e.Item.Width - 4), Math.Max(1, e.Item.Height - 2));
            using var path = RoundedRectangle(bounds, 6);
            using var brush = new SolidBrush(Color.FromArgb(42, 69, 61));
            using var pen = new Pen(Color.FromArgb(150, 141, 226, 193), 1f);
            e.Graphics.FillPath(brush, path);
            e.Graphics.DrawPath(pen, path);
        }

        protected override void OnRenderSeparator(Forms.ToolStripSeparatorRenderEventArgs e)
        {
            var y = e.Item.ContentRectangle.Top + e.Item.ContentRectangle.Height / 2;
            var left = e.Item.ContentRectangle.Left + 14;
            var right = e.Item.ContentRectangle.Right - 14;
            if (right <= left) return;

            using var pen = new Pen(Color.FromArgb(95, 141, 226, 193), 1f);
            e.Graphics.DrawLine(pen, left, y, right, y);
        }

        protected override void OnRenderItemText(Forms.ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Selected ? Color.FromArgb(170, 241, 218) : Color.FromArgb(234, 239, 244);
            base.OnRenderItemText(e);
        }

        protected override void OnRenderToolStripBorder(Forms.ToolStripRenderEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var bounds = new Rectangle(0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
            using var outerPen = new Pen(Color.FromArgb(165, 141, 226, 193), 1.4f);
            using var outerPath = RoundedRectangle(bounds, 10);
            e.Graphics.DrawPath(outerPen, outerPath);
            var innerBounds = Rectangle.Inflate(bounds, -2, -2);
            if (innerBounds.Width > 0 && innerBounds.Height > 0)
            {
                using var innerPen = new Pen(Color.FromArgb(95, 73, 91, 100), 1f);
                using var innerPath = RoundedRectangle(innerBounds, 8);
                e.Graphics.DrawPath(innerPen, innerPath);
            }
        }
    }
}


