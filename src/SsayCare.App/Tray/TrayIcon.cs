using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using SsayCare.App.Infrastructure;
using SsayCare.App.Services;
using SsayCare.Localization;

namespace SsayCare.App.Tray;

/// <summary>
/// Bildirim alanı simgesi: ana pencere, yüzen buton aç/kapa, hızlı temizlik, çıkış. Yüzen butonun tüm eylemleri burada da
/// bulunur; böylece klavyeyle (Win+B → simge → menü) erişilebilir ve buton kapalıyken de kullanılabilir.
/// Aynı zamanda <see cref="IUserNotifier"/>: kısa sonuç bildirimleri balon olarak gösterilir.
/// </summary>
public sealed class TrayIcon : IUserNotifier, IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly Icon _image;
    private readonly ToolStripMenuItem _fabItem;
    private readonly ISettingsStore _settings;

    public TrayIcon(ISettingsStore settings, Action openMain, Func<Task> quickClean, Action exit)
    {
        _settings = settings;
        _image = CreateIcon();
        _fabItem = new ToolStripMenuItem(Loc.Get("tray.fab")) { CheckOnClick = true, Checked = settings.Current.FloatingButton.Visible };
        _fabItem.CheckedChanged += (_, _) =>
        {
            if (_settings.Current.FloatingButton.Visible != _fabItem.Checked)
            {
                _settings.Save(_settings.Current with { FloatingButton = _settings.Current.FloatingButton with { Visible = _fabItem.Checked } });
            }
        };
        settings.Changed += OnSettingsChanged;

        var menu = new ContextMenuStrip();
        menu.Items.Add(Loc.Get("tray.open"), null, (_, _) => openMain());
        menu.Items.Add(Loc.Get("tray.quick-clean"), null, async (_, _) => await quickClean());
        menu.Items.Add(_fabItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(Loc.Get("tray.exit"), null, (_, _) => exit());

        _icon = new NotifyIcon
        {
            Icon = _image,
            Text = "SSAY Care",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                openMain();
            }
        };
    }

    public void Notify(string message)
    {
        if (!string.IsNullOrWhiteSpace(message))
        {
            _icon.ShowBalloonTip(4000, "SSAY Care", message, ToolTipIcon.None);
        }
    }

    public void Dispose()
    {
        _settings.Changed -= OnSettingsChanged;
        _icon.Visible = false;
        _icon.ContextMenuStrip?.Dispose();
        _icon.Dispose();
        _image.Dispose();
    }

    private void OnSettingsChanged(object? sender, AppSettings settings) => _fabItem.Checked = settings.FloatingButton.Visible;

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
