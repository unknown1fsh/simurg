using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using SsayCare.App.FloatingButton;
using SsayCare.App.Infrastructure;
using SsayCare.App.Services;
using SsayCare.App.ViewModels;
using SsayCare.Localization;
using Screen = System.Windows.Forms.Screen;

namespace SsayCare.App.Views;

/// <summary>
/// Yüzen buton penceresi (CLAUDE.md §7). Odak çalmaz (WS_EX_NOACTIVATE), Alt+Tab'da görünmez (WS_EX_TOOLWINDOW),
/// konumu fiziksel piksel + monitör kimliğiyle yönetir (Per-Monitor V2). Zamanlayıcılar yalnızca gerektiğinde çalışır:
/// boşta tek iş 2 sn'lik tam ekran sorgusudur (performans bütçesi: &lt; %0,5 CPU).
/// </summary>
public partial class FloatingButtonWindow
{
    private const int HotkeyId = 0x5343; // "SC"
    private const uint VirtualKeyS = 0x53;
    private const int ClickTolerancePixels = 4;

    private static readonly TimeSpan FullScreenPollInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan RingRefreshInterval = TimeSpan.FromMinutes(5);

    private readonly FloatingButtonViewModel _vm;
    private readonly ISettingsStore _settings;
    private readonly IUserNotifier _notifier;
    private readonly DispatcherTimer _fullScreenTimer;
    private readonly DispatcherTimer _ringTimer;
    private readonly DispatcherTimer _statusTimer;
    private IntPtr _hwnd;
    private bool _sessionHidden;
    private bool _fullScreen;
    private Placement? _docked;
    private bool _peeked;
    private ButtonPosition? _lastSavedPosition;
    private int _lastSize;

    public FloatingButtonWindow(FloatingButtonViewModel vm, ISettingsStore settings, IUserNotifier notifier)
    {
        _vm = vm;
        _settings = settings;
        _notifier = notifier;
        DataContext = vm;
        InitializeComponent();

        _fullScreenTimer = new DispatcherTimer(FullScreenPollInterval, DispatcherPriority.Background, (_, _) => CheckFullScreen(), Dispatcher);
        _ringTimer = new DispatcherTimer(RingRefreshInterval, DispatcherPriority.Background, async (_, _) => await _vm.RefreshRingAsync(), Dispatcher);
        _statusTimer = new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Background, (_, _) => _vm.SampleStatus(), Dispatcher);
        _statusTimer.Stop();

        _settings.Changed += OnSettingsChanged;
        _vm.PropertyChanged += OnViewModelChanged;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

        Root.MouseLeftButtonDown += OnRootMouseLeftButtonDown;
        Root.MouseEnter += (_, _) => OnHover(true);
        Root.MouseLeave += (_, _) => OnHover(false);
        _lastSize = _settings.Current.FloatingButton.Size;
        _lastSavedPosition = _settings.Current.FloatingButton.Position;
        ApplyAppearance(_settings.Current.FloatingButton);
    }

    /// <summary>Ayar + oturum gizleme + tam ekran durumuna göre görünürlüğü uygular. Tray ve kısayol da bunu kullanır.</summary>
    public void UpdateVisibility()
    {
        var visible = _settings.Current.FloatingButton.Visible && !_sessionHidden && !_fullScreen;
        if (visible && !IsVisible)
        {
            Show();
            PlaceFromSettings();
            _ringTimer.Start();
            _ = _vm.RefreshRingAsync();
        }
        else if (!visible && IsVisible)
        {
            QuickMenu.IsOpen = false;
            _ringTimer.Stop();
            Hide();
        }

        // Tam ekran izleme yalnızca buton açıkken (ya da tam ekran yüzünden gizliyken) gerekir.
        var watchFullScreen = _settings.Current.FloatingButton is { Visible: true, HideInFullScreen: true } && !_sessionHidden;
        if (watchFullScreen)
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

    public void ResetPosition() =>
        _settings.Save(_settings.Current with { FloatingButton = _settings.Current.FloatingButton with { Position = null } });

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        NativeMethods.AddExtendedStyle(_hwnd, NativeMethods.WsExToolWindow | NativeMethods.WsExNoActivate);
        HwndSource.FromHwnd(_hwnd)?.AddHook(WndProc);
        if (!NativeMethods.RegisterHotKey(_hwnd, HotkeyId, NativeMethods.ModControl | NativeMethods.ModAlt | NativeMethods.ModNoRepeat, VirtualKeyS))
        {
            _notifier.Notify(Loc.Get("fab.hotkey-unavailable"));
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        // Statik olay: abonelik bırakılmazsa pencere ömür boyu bellekte kalır.
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        _settings.Changed -= OnSettingsChanged;
        _vm.PropertyChanged -= OnViewModelChanged;
        _fullScreenTimer.Stop();
        _ringTimer.Stop();
        _statusTimer.Stop();
        if (_hwnd != IntPtr.Zero)
        {
            NativeMethods.UnregisterHotKey(_hwnd, HotkeyId);
        }

        base.OnClosed(e);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WmGetMinMaxInfo)
        {
            // Windows kenarlıksız pencerelere de en az ~136 px genişlik uygular (SM_CXMINTRACK); düzeltilmezse pencere
            // butondan geniş olur, kenara yapışma kayar ve saydam şeritler alttaki uygulamanın tıklamalarını yutar.
            NativeMethods.SetMinimumTrackSize(lParam, 1, 1);
            handled = true;
            return IntPtr.Zero;
        }

        if (msg == NativeMethods.WmHotKey && wParam.ToInt32() == HotkeyId)
        {
            _sessionHidden = IsVisible;
            UpdateVisibility();
            handled = true;
        }

        return IntPtr.Zero;
    }

    private void OnRootMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2)
        {
            QuickMenu.IsOpen = false;
            _vm.OpenMainCommand.Execute(null);
            return;
        }

        var before = CurrentRect();
        try
        {
            DragMove();
        }
        catch (InvalidOperationException)
        {
            // Fare zaten bırakıldıysa DragMove atar; tıklama olarak değerlendirilir.
        }

        var after = CurrentRect();
        if (Math.Abs(after.Left - before.Left) <= ClickTolerancePixels && Math.Abs(after.Top - before.Top) <= ClickTolerancePixels)
        {
            QuickMenu.IsOpen = !QuickMenu.IsOpen;
            return;
        }

        CommitDrop(after);
    }

    private void CommitDrop(PixelRect rect)
    {
        var screen = Screen.FromHandle(_hwnd);
        var work = ToPixelRect(screen.WorkingArea);
        var size = rect.Width;
        var options = _settings.Current.FloatingButton;
        var placement = options.SnapToEdge ? EdgeSnapper.Snap(work, rect.Left, rect.Top, size) : EdgeSnapper.Clamp(work, rect.Left, rect.Top, size);
        Dock(placement, size, options.PeekAtEdge);

        _lastSavedPosition = EdgeSnapper.ToRelative(screen.DeviceName, work, placement, size);
        _settings.Save(_settings.Current with { FloatingButton = options with { Position = _lastSavedPosition } });
    }

    /// <summary>Kayıtlı göreli konumu geçerli monitör düzenine uygular; monitör yoksa birincil monitöre döner.</summary>
    private void PlaceFromSettings()
    {
        if (_hwnd == IntPtr.Zero || !IsVisible)
        {
            return;
        }

        var options = _settings.Current.FloatingButton;
        var size = CurrentRect().Width;
        var position = options.Position;
        var screen = (position is null ? null : Screen.AllScreens.FirstOrDefault(s => s.DeviceName == position.Monitor)) ?? Screen.PrimaryScreen!;
        var work = ToPixelRect(screen.WorkingArea);
        var placement = position is null ? EdgeSnapper.Default(work, size) : EdgeSnapper.FromRelative(work, position, size);
        if (options.SnapToEdge)
        {
            placement = EdgeSnapper.Snap(work, placement.X, placement.Y, size);
        }

        Dock(placement, size, options.PeekAtEdge);
    }

    private void Dock(Placement placement, int size, bool peek)
    {
        _docked = placement;
        _peeked = peek && placement.Edge is not null;
        var target = _peeked ? EdgeSnapper.Peek(placement, size) : placement;
        NativeMethods.MoveWindow(_hwnd, target.X, target.Y);
    }

    private void OnHover(bool inside)
    {
        var idle = _settings.Current.FloatingButton.IdleOpacity;
        if (inside)
        {
            Opacity = 1;
            if (_peeked && _docked is { } docked)
            {
                NativeMethods.MoveWindow(_hwnd, docked.X, docked.Y);
            }
        }
        else if (!QuickMenu.IsOpen && Mouse.LeftButton == MouseButtonState.Released)
        {
            Opacity = idle;
            if (_peeked && _docked is { } docked)
            {
                var peek = EdgeSnapper.Peek(docked, CurrentRect().Width);
                NativeMethods.MoveWindow(_hwnd, peek.X, peek.Y);
            }
        }
    }

    private void OnQuickMenuOpened(object? sender, EventArgs e)
    {
        Opacity = 1;
        _vm.SampleStatus();
        _statusTimer.Start();
    }

    private void OnQuickMenuClosed(object? sender, EventArgs e)
    {
        _statusTimer.Stop();
        OnHover(Root.IsMouseOver);
    }

    private void OnMenuActionClick(object sender, RoutedEventArgs e) => QuickMenu.IsOpen = false;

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
        ApplyAppearance(settings.FloatingButton);
        UpdateVisibility();

        // Kendi kaydettiğimiz konum geri gelince yeniden yerleştirme yok (sürükleme sonrası titreme olmasın).
        var sizeChanged = settings.FloatingButton.Size != _lastSize;
        _lastSize = settings.FloatingButton.Size;
        if (sizeChanged || settings.FloatingButton.Position != _lastSavedPosition)
        {
            _lastSavedPosition = settings.FloatingButton.Position;
            Dispatcher.BeginInvoke(PlaceFromSettings, DispatcherPriority.Loaded);
        }
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(PlaceFromSettings, DispatcherPriority.Background);

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(FloatingButtonViewModel.IsWorking))
        {
            return;
        }

        // Animasyon yalnızca iş sürerken çalışır; boşta kompozisyon maliyeti yok.
        if (_vm.IsWorking)
        {
            BusyRotation.BeginAnimation(System.Windows.Media.RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.2)) { RepeatBehavior = RepeatBehavior.Forever });
        }
        else
        {
            BusyRotation.BeginAnimation(System.Windows.Media.RotateTransform.AngleProperty, null);
        }
    }

    private void ApplyAppearance(FloatingButtonSettings options)
    {
        Root.Width = options.Size;
        Root.Height = options.Size;
        Width = options.Size;
        Height = options.Size;
        if (!Root.IsMouseOver && !QuickMenu.IsOpen)
        {
            Opacity = options.IdleOpacity;
        }
    }

    private PixelRect CurrentRect() =>
        NativeMethods.GetWindowRect(_hwnd, out var r) ? new PixelRect(r.Left, r.Top, r.Right, r.Bottom) : default;

    private static PixelRect ToPixelRect(System.Drawing.Rectangle r) => new(r.Left, r.Top, r.Right, r.Bottom);
}
