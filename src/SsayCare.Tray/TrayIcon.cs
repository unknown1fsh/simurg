using System.Drawing;
using System.Drawing.Drawing2D;
using SsayCare.Client;
using SsayCare.Client.GameMode;
using SsayCare.Client.Settings;
using SsayCare.Localization;
using SsayCare.Tray.Interop;

namespace SsayCare.Tray;

/// <summary>Tray menüsünün dışarıya açtığı eylemler.</summary>
internal sealed record TrayActions(Action OpenMain, Func<Task> QuickClean, Func<GameModeService?> GameMode, Action Exit);

/// <summary>
/// Bildirim alanı simgesi: ana pencere, hızlı temizlik, yüzen buton aç/kapa, çıkış. Yüzen butonun tüm eylemleri burada da
/// bulunur; böylece klavyeyle (Win+B → simge → menü) erişilebilir ve buton kapalıyken de kullanılabilir.
/// Aynı zamanda <see cref="IUserNotifier"/>: kısa sonuç bildirimleri balon olarak gösterilir.
/// </summary>
internal sealed class TrayIcon : IUserNotifier, IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly Icon _image;
    private readonly ISettingsStore _settings;
    private readonly TrayActions _actions;
    private ToolStripMenuItem? _fabItem;

    public TrayIcon(ISettingsStore settings, TrayActions actions)
    {
        _settings = settings;
        _actions = actions;
        _image = CreateIcon();
        _icon = new NotifyIcon
        {
            Icon = _image,
            Text = "SSAY Care",
            ContextMenuStrip = BuildMenu(),
            Visible = true,
        };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                _actions.OpenMain();
            }
        };
        settings.Changed += OnSettingsChanged;
    }

    public void Notify(string message)
    {
        if (!string.IsNullOrWhiteSpace(message))
        {
            _icon.ShowBalloonTip(4000, "SSAY Care", message, ToolTipIcon.None);
        }
    }

    /// <summary>Dil değişince menü metinleri yeniden kurulur.</summary>
    public void RefreshTexts()
    {
        var old = _icon.ContextMenuStrip;
        _icon.ContextMenuStrip = BuildMenu();
        old?.Dispose();
    }

    public void Dispose()
    {
        _settings.Changed -= OnSettingsChanged;
        _icon.Visible = false;
        _icon.ContextMenuStrip?.Dispose();
        _icon.Dispose();
        _image.Dispose();
    }

    private ContextMenuStrip BuildMenu()
    {
        var fabItem = new ToolStripMenuItem(Loc.Get("tray.fab")) { CheckOnClick = true, Checked = _settings.Current.FloatingButton.Visible };
        fabItem.CheckedChanged += (_, _) =>
        {
            var visible = fabItem.Checked;
            if (_settings.Current.FloatingButton.Visible != visible)
            {
                _settings.Update(s => s with { FloatingButton = s.FloatingButton with { Visible = visible } });
            }
        };
        _fabItem = fabItem;

        // Oyun Modu durumu her menü açılışında servisten okunur; tıklama yalnızca servisi tetikler.
        var gameModeItem = new ToolStripMenuItem(Loc.Get("tray.game-mode"));
        gameModeItem.Click += (_, _) => _actions.GameMode()?.Toggle();

        var menu = new ContextMenuStrip();
        menu.Opening += (_, _) => gameModeItem.Checked = _actions.GameMode()?.IsActive == true;
        menu.Items.Add(Loc.Get("tray.open"), null, (_, _) => _actions.OpenMain());
        menu.Items.Add(Loc.Get("tray.quick-clean"), null, async (_, _) => await _actions.QuickClean());
        menu.Items.Add(gameModeItem);
        menu.Items.Add(fabItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Loc.Get("tray.exit"), null, (_, _) => _actions.Exit());
        return menu;
    }

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        if (_fabItem is not null)
        {
            _fabItem.Checked = settings.FloatingButton.Visible;
        }
    }

    // Paket ikonu (MSIX/WiX) Faz 5'te; o zamana kadar kod ile çizilen, sistem ölçeğine uygun basit simge.
    private static Icon CreateIcon()
    {
        var size = SystemInformation.SmallIconSize.Width;
        using var bitmap = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var ring = new Pen(Color.FromArgb(67, 160, 71), Math.Max(2, size / 8f));
            using var fill = new SolidBrush(Color.FromArgb(32, 32, 32));
            var inset = size / 8f;
            g.FillEllipse(fill, inset, inset, size - (2 * inset), size - (2 * inset));
            g.DrawEllipse(ring, inset, inset, size - (2 * inset), size - (2 * inset));
        }

        var handle = bitmap.GetHicon();
        try
        {
            // FromHandle tutamağın sahibi olmaz; kopyalayıp yerel tutamağı serbest bırakıyoruz (GDI sızıntısı olmasın).
            using var temp = Icon.FromHandle(handle);
            return (Icon)temp.Clone();
        }
        finally
        {
            NativeMethods.DestroyIcon(handle);
        }
    }
}
