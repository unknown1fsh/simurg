using System.ComponentModel;
using System.Drawing;
using Microsoft.Win32;
using SsayCare.Client;
using SsayCare.Client.FloatingButton;
using SsayCare.Client.GameMode;
using SsayCare.Client.Settings;
using SsayCare.Localization;
using SsayCare.Tray.Interop;
using UiTimer = System.Windows.Forms.Timer;

namespace SsayCare.Tray.FloatingButton;

/// <summary>Yüzen butonun dışarıya açtığı eylemler (süreçler arası: ana pencere ayrı süreçtir).</summary>
internal sealed record FabActions(Action OpenMain, Action OpenSettings);

/// <summary>
/// Yüzen buton (CLAUDE.md §7). Katmanlı pencere, piksel başı alfa ile GDI+ bitmap'i gösterir: saydam köşeler tıklamayı
/// alttaki uygulamaya bırakır. Odak çalmaz (WS_EX_NOACTIVATE), Alt+Tab'da görünmez (WS_EX_TOOLWINDOW). Konum fiziksel
/// piksel + monitör kimliğiyle yönetilir (Per-Monitor V2). Zamanlayıcılar yalnızca gerektiğinde çalışır: boşta tek iş
/// 2 sn'lik tam ekran sorgusudur (performans bütçesi: &lt; %0,5 CPU).
/// </summary>
internal sealed class FabWindow : Form
{
    private const int HotkeyId = 0x5343; // "SC"
    private const uint VirtualKeyS = 0x53;
    private const int ClickTolerancePixels = 4;
    private const int MenuGapPixels = 8;

    private static readonly TimeSpan MenuReopenGuard = TimeSpan.FromMilliseconds(300);

    private readonly ISettingsStore _settings;
    private readonly IEngineGateway _engine;
    private readonly QuickCleanService _quickClean;
    private readonly GameModeService _gameMode;
    private readonly SystemSnapshot _snapshot;
    private readonly IUserNotifier _notifier;
    private readonly FabActions _actions;
    private readonly UiTimer _fullScreenTimer = new() { Interval = 2000 };
    private readonly UiTimer _ringTimer = new() { Interval = (int)TimeSpan.FromMinutes(5).TotalMilliseconds };
    private readonly UiTimer _busyTimer = new() { Interval = 33 };

    private FabPalette _palette;
    private HealthRing _ring;
    private float _busyAngle;
    private bool _hover;
    private bool _sessionHidden;
    private bool _fullScreen;
    private bool _hotkeyRegistered;
    private PixelRect _bounds;
    private double _scale = 1;
    private Placement? _docked;
    private bool _peeked;
    private ButtonPosition? _lastSavedPosition;
    private int _lastSize;
    private Point? _pressAt;
    private PixelRect _pressBounds;
    private bool _dragging;
    private bool _suppressToggle;
    private QuickMenuForm? _menu;
    private DateTime _menuClosedAt;

    public FabWindow(ISettingsStore settings, IEngineGateway engine, QuickCleanService quickClean, GameModeService gameMode, SystemSnapshot snapshot, IUserNotifier notifier, FabActions actions)
    {
        _settings = settings;
        _engine = engine;
        _quickClean = quickClean;
        _gameMode = gameMode;
        _snapshot = snapshot;
        _notifier = notifier;
        _actions = actions;
        _palette = FabPalette.For(settings.Current.Theme);
        _lastSize = settings.Current.FloatingButton.Size;
        _lastSavedPosition = settings.Current.FloatingButton.Position;

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        Text = Loc.Get("fab.name");
        AccessibleName = Text;
        AccessibleRole = AccessibleRole.PushButton;

        _fullScreenTimer.Tick += (_, _) => CheckFullScreen();
        _ringTimer.Tick += async (_, _) => await RefreshRingAsync();
        _busyTimer.Tick += (_, _) =>
        {
            _busyAngle = (_busyAngle + 9) % 360;
            Render();
        };

        _settings.Changed += OnSettingsChanged;
        _quickClean.PropertyChanged += OnQuickCleanChanged;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

        // Kısayol gizliyken de çalışmalı: tutamak pencere gösterilmeden oluşturulur.
        _ = Handle;
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= NativeMethods.WsExLayered | NativeMethods.WsExToolWindow | NativeMethods.WsExNoActivate | NativeMethods.WsExTopmost;
            return cp;
        }
    }

    /// <summary>Ayar + oturum gizleme + tam ekran durumuna göre görünürlüğü uygular. Tray ve kısayol da bunu kullanır.</summary>
    public void UpdateVisibility()
    {
        var options = _settings.Current.FloatingButton;
        var visible = options.Visible && !_sessionHidden && !_fullScreen;
        if (visible && !Visible)
        {
            Show();
            PlaceFromSettings();
            _ringTimer.Start();
            _ = RefreshRingAsync();
        }
        else if (!visible && Visible)
        {
            CloseMenu();
            _ringTimer.Stop();
            Hide();
        }

        // Tam ekran izleme yalnızca buton açıkken (ya da tam ekran yüzünden gizliyken) gerekir.
        if (options is { Visible: true, HideInFullScreen: true } && !_sessionHidden)
        {
            _fullScreenTimer.Start();
        }
        else
        {
            _fullScreenTimer.Stop();
            _fullScreen = false;
        }
    }

    public void HideForSession()
    {
        _sessionHidden = true;
        UpdateVisibility();
    }

    public void ResetPosition() => _settings.Update(s => s with { FloatingButton = s.FloatingButton with { Position = null } });

    /// <summary>Dil değişince erişilebilir ad güncellenir.</summary>
    public void RefreshTexts()
    {
        Text = Loc.Get("fab.name");
        AccessibleName = Text;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        _hotkeyRegistered = NativeMethods.RegisterHotKey(Handle, HotkeyId, NativeMethods.ModControl | NativeMethods.ModAlt | NativeMethods.ModNoRepeat, VirtualKeyS);
        if (!_hotkeyRegistered)
        {
            _notifier.Notify(Loc.Get("fab.hotkey-unavailable"));
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == NativeMethods.WmMouseActivate)
        {
            // Tıklama pencereyi etkinleştirmez: oyun ya da yazı akışındaki uygulama odağını korur.
            m.Result = NativeMethods.MaNoActivate;
            return;
        }

        if (m.Msg == NativeMethods.WmHotKey && m.WParam.ToInt32() == HotkeyId)
        {
            _sessionHidden = Visible;
            UpdateVisibility();
            return;
        }

        base.WndProc(ref m);
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);

        // Boyutu WinForms değil biz yönetiriz (monitör DPI'ı × ayardaki boyut).
        e.Cancel = true;
        var center = Center(_bounds);
        _scale = NativeMethods.MonitorScaleAt(center.X, center.Y);
        var size = PixelSize();
        _bounds = new PixelRect(center.X - (size / 2), center.Y - (size / 2), center.X - (size / 2) + size, center.Y - (size / 2) + size);
        Render();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left)
        {
            return;
        }

        if (e.Clicks >= 2)
        {
            _suppressToggle = true;
            CloseMenu();
            _actions.OpenMain();
            return;
        }

        // Menü açıkken butona basmak menüyü kapatır (menü odak kaybıyla zaten kapanır); yeniden açmamalı.
        _suppressToggle = _menu is not null || DateTime.UtcNow - _menuClosedAt < MenuReopenGuard;
        _pressAt = MousePosition;
        _pressBounds = _bounds;
        _dragging = false;
        Capture = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_pressAt is not { } start || (MouseButtons & MouseButtons.Left) == 0)
        {
            return;
        }

        var now = MousePosition;
        var dx = now.X - start.X;
        var dy = now.Y - start.Y;
        if (!_dragging && (Math.Abs(dx) > ClickTolerancePixels || Math.Abs(dy) > ClickTolerancePixels))
        {
            _dragging = true;
            CloseMenu();
        }

        if (_dragging)
        {
            _bounds = new PixelRect(_pressBounds.Left + dx, _pressBounds.Top + dy, _pressBounds.Right + dx, _pressBounds.Bottom + dy);
            NativeMethods.MoveWindow(Handle, _bounds.Left, _bounds.Top);
            UpdateBounds();
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Right)
        {
            ShowContextMenu();
            return;
        }

        if (e.Button != MouseButtons.Left || _pressAt is null)
        {
            return;
        }

        Capture = false;
        _pressAt = null;
        if (_dragging)
        {
            _dragging = false;
            CommitDrop();
        }
        else if (!_suppressToggle)
        {
            ToggleMenu();
        }

        UpdateHover(ClientRectangle.Contains(PointToClient(MousePosition)));
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        UpdateHover(true);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (!_dragging)
        {
            UpdateHover(false);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            // Statik olaylar: abonelik bırakılmazsa pencere süreç ömrü boyunca bellekte kalır.
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
            _settings.Changed -= OnSettingsChanged;
            _quickClean.PropertyChanged -= OnQuickCleanChanged;
            if (_hotkeyRegistered && IsHandleCreated)
            {
                NativeMethods.UnregisterHotKey(Handle, HotkeyId);
            }

            _menu?.Dispose();
            _fullScreenTimer.Dispose();
            _ringTimer.Dispose();
            _busyTimer.Dispose();
        }

        base.Dispose(disposing);
    }

    private int PixelSize() => (int)Math.Round(_settings.Current.FloatingButton.Size * _scale);

    private async Task RefreshRingAsync()
    {
        var ring = await HealthProbe.ProbeAsync(_engine, CancellationToken.None);
        if (ring != _ring && !IsDisposed)
        {
            _ring = ring;
            Render();
        }
    }

    private void CommitDrop()
    {
        var center = Center(_bounds);
        var screen = Screen.FromPoint(center);
        var work = ToPixelRect(screen.WorkingArea);
        _scale = NativeMethods.MonitorScaleAt(center.X, center.Y);
        var size = PixelSize();
        var options = _settings.Current.FloatingButton;
        var placement = options.SnapToEdge
            ? EdgeSnapper.Snap(work, _bounds.Left, _bounds.Top, size)
            : EdgeSnapper.Clamp(work, _bounds.Left, _bounds.Top, size);
        DockAt(placement, size, options.PeekAtEdge);

        _lastSavedPosition = EdgeSnapper.ToRelative(screen.DeviceName, work, placement, size);
        var saved = _lastSavedPosition;
        _settings.Update(s => s with { FloatingButton = s.FloatingButton with { Position = saved } });
    }

    /// <summary>Kayıtlı göreli konumu geçerli monitör düzenine uygular; monitör yoksa birincil monitöre döner.</summary>
    private void PlaceFromSettings()
    {
        if (!Visible)
        {
            return;
        }

        var options = _settings.Current.FloatingButton;
        var position = options.Position;
        var screen = (position is null ? null : Screen.AllScreens.FirstOrDefault(s => s.DeviceName == position.Monitor)) ?? Screen.PrimaryScreen!;
        var work = ToPixelRect(screen.WorkingArea);
        var workCenter = Center(work);
        _scale = NativeMethods.MonitorScaleAt(workCenter.X, workCenter.Y);
        var size = PixelSize();
        var placement = position is null ? EdgeSnapper.Default(work, size) : EdgeSnapper.FromRelative(work, position, size);
        if (options.SnapToEdge)
        {
            placement = EdgeSnapper.Snap(work, placement.X, placement.Y, size);
        }

        DockAt(placement, size, options.PeekAtEdge);
    }

    private void DockAt(Placement placement, int size, bool peek)
    {
        _docked = placement;
        _peeked = peek && placement.Edge is not null;
        var target = _peeked && !_hover ? EdgeSnapper.Peek(placement, size) : placement;
        _bounds = new PixelRect(target.X, target.Y, target.X + size, target.Y + size);
        Render();
    }

    private void UpdateHover(bool inside)
    {
        var active = inside || _menu is not null || _dragging;
        if (active == _hover)
        {
            return;
        }

        _hover = active;
        if (_peeked && _docked is { } docked)
        {
            var size = _bounds.Width;
            var target = _hover ? docked : EdgeSnapper.Peek(docked, size);
            _bounds = new PixelRect(target.X, target.Y, target.X + size, target.Y + size);
        }

        Render();
    }

    /// <summary>Durum değişince bir kez çizer; boşta çizim yok.</summary>
    private void Render()
    {
        if (!IsHandleCreated || _bounds.Width <= 0)
        {
            return;
        }

        var size = _bounds.Width;
        var opacity = _hover ? 1.0 : _settings.Current.FloatingButton.IdleOpacity;
        float? busy = _quickClean.IsRunning ? _busyAngle : null;
        using var bitmap = FabRenderer.Render(size, _scale, _ring, busy, SystemColors.Highlight, _palette);
        var hbitmap = bitmap.GetHbitmap(Color.FromArgb(0));
        try
        {
            NativeMethods.UpdateLayered(Handle, hbitmap, _bounds.Left, _bounds.Top, size, size, (byte)Math.Round(opacity * 255));
        }
        finally
        {
            NativeMethods.DeleteObject(hbitmap);
        }

        // UpdateLayeredWindow WinForms'un önbelleğindeki sınırları güncellemez; isabet testi ve UI Automation gerçek
        // dikdörtgeni görsün diye pencereden yeniden okunur.
        UpdateBounds();
    }

    private void ToggleMenu()
    {
        if (_menu is not null)
        {
            CloseMenu();
            return;
        }

        var menu = new QuickMenuForm(_palette, _quickClean, _gameMode, _snapshot, () =>
        {
            CloseMenu();
            _actions.OpenMain();
        });
        _ = menu.Handle; // DPI ölçeklemesi tutamakla yapılır; yerleşimden önce gerçek boyut gerekir.
        menu.PerformLayout();
        var anchor = _docked is { } docked ? new PixelRect(docked.X, docked.Y, docked.X + _bounds.Width, docked.Y + _bounds.Height) : _bounds;
        var work = ToPixelRect(Screen.FromPoint(Center(anchor)).WorkingArea);
        var rect = MenuPlacement.Place(anchor, work, menu.Width, menu.Height, (int)Math.Round(MenuGapPixels * _scale));
        menu.Location = new Point(rect.Left, rect.Top);
        menu.FormClosed += (_, _) =>
        {
            _menu = null;
            _menuClosedAt = DateTime.UtcNow;
            menu.Dispose();
            UpdateHover(Visible && ClientRectangle.Contains(PointToClient(MousePosition)));
        };
        _menu = menu;
        UpdateHover(true);
        menu.Show();
        menu.Activate();
    }

    private void CloseMenu() => _menu?.Close();

    private void ShowContextMenu()
    {
        // Her açılışta kurulur: dil değişikliği anında yansır, boşta bellek tutulmaz.
        var menu = new ContextMenuStrip();
        menu.Items.Add(Loc.Get("fab.hide"), null, (_, _) => HideForSession());
        menu.Items.Add(Loc.Get("fab.reset"), null, (_, _) => ResetPosition());
        menu.Items.Add(Loc.Get("fab.settings"), null, (_, _) => _actions.OpenSettings());
        menu.Closed += (_, _) => BeginInvoke(menu.Dispose);
        menu.Show(MousePosition);
    }

    private void CheckFullScreen()
    {
        var state = NativeMethods.QueryNotificationState();
        var fullScreen = state is NativeMethods.NotificationState.Busy
            or NativeMethods.NotificationState.RunningD3DFullScreen
            or NativeMethods.NotificationState.PresentationMode;
        if (fullScreen != _fullScreen)
        {
            _fullScreen = fullScreen;
            UpdateVisibility();
        }
    }

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        _palette = FabPalette.For(settings.Theme);
        UpdateVisibility();

        // Kendi kaydettiğimiz konum geri gelince yeniden yerleştirme yok (sürükleme sonrası titreme olmasın).
        var sizeChanged = settings.FloatingButton.Size != _lastSize;
        _lastSize = settings.FloatingButton.Size;
        if (sizeChanged || settings.FloatingButton.Position != _lastSavedPosition)
        {
            _lastSavedPosition = settings.FloatingButton.Position;
            PlaceFromSettings();
        }
        else
        {
            Render();
        }
    }

    private void OnQuickCleanChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(QuickCleanService.IsRunning))
        {
            return;
        }

        // Animasyon yalnızca iş sürerken çalışır; boşta zamanlayıcı yok.
        if (_quickClean.IsRunning)
        {
            _busyTimer.Start();
        }
        else
        {
            _busyTimer.Stop();
            Render();
            _ = RefreshRingAsync();
        }
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        if (IsHandleCreated)
        {
            BeginInvoke(PlaceFromSettings);
        }
    }

    private void OnUserPreferenceChanged(object? sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color && IsHandleCreated)
        {
            BeginInvoke(() =>
            {
                _palette = FabPalette.For(_settings.Current.Theme);
                Render();
            });
        }
    }

    private static Point Center(PixelRect r) => new(r.Left + (r.Width / 2), r.Top + (r.Height / 2));

    private static PixelRect ToPixelRect(Rectangle r) => new(r.Left, r.Top, r.Right, r.Bottom);
}
