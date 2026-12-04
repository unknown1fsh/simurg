using System.ComponentModel;
using System.Drawing;
using SsayCare.Client;
using SsayCare.Client.GameMode;
using SsayCare.Localization;
using SsayCare.Tray.Interop;
using UiTimer = System.Windows.Forms.Timer;

namespace SsayCare.Tray.FloatingButton;

/// <summary>
/// Yüzen butonun hızlı eylem menüsü: Hızlı Temizlik, Oyun Modu (güç planı), anlık durum kartı, ana pencereyi aç.
/// Standart WinForms denetimleri kullanılır: klavye (Tab/Enter/Esc) ve Ekran Okuyucu desteği hazır gelir. Bunun için menü
/// açılınca odak alır, odak kaybında kapanır (ADR-0017). Durum kartı yalnızca menü açıkken 2 sn'de bir örneklenir.
/// </summary>
internal sealed class QuickMenuForm : Form
{
    private const int ContentWidth = 224;

    private readonly QuickCleanService _quickClean;
    private readonly GameModeService _gameMode;
    private readonly SystemSnapshot _snapshot;
    private readonly FabPalette _palette;
    private readonly UiTimer _statusTimer = new() { Interval = 2000 };
    private readonly Button _quickCleanButton;
    private readonly Button _gameModeButton;
    private readonly Label _result;
    private readonly Label _cpu;
    private readonly Label _memory;
    private readonly Label _disk;

    public QuickMenuForm(FabPalette palette, QuickCleanService quickClean, GameModeService gameMode, SystemSnapshot snapshot, Action openMain)
    {
        _palette = palette;
        _quickClean = quickClean;
        _gameMode = gameMode;
        _snapshot = snapshot;

        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        KeyPreview = true;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(8);
        BackColor = palette.OpaqueSurface;
        ForeColor = palette.Foreground;
        Font = SystemFonts.MessageBoxFont ?? Font;
        Text = Loc.Get("fab.name");
        AccessibleName = Text;

        _quickCleanButton = CreateButton(Loc.Get("fab.quick-clean"), primary: true);
        _quickCleanButton.Click += async (_, _) => await _quickClean.RunAsync();
        _gameModeButton = CreateButton(string.Empty, primary: false);
        _gameModeButton.Click += (_, _) => _gameMode.Toggle();
        _result = CreateLabel(palette.OpaqueSecondaryForeground);
        var open = CreateButton(Loc.Get("fab.open"), primary: false);
        open.Click += (_, _) => openMain();

        var title = CreateLabel(palette.Foreground);
        title.Text = Loc.Get("fab.status");
        title.Font = new Font(Font, FontStyle.Bold);
        _cpu = CreateLabel(palette.OpaqueSecondaryForeground);
        _memory = CreateLabel(palette.OpaqueSecondaryForeground);
        _disk = CreateLabel(palette.OpaqueSecondaryForeground);
        var card = CreateStack();
        card.BackColor = palette.Card;
        card.Padding = new Padding(8, 6, 8, 6);
        card.Margin = new Padding(0, 6, 0, 6);
        card.AccessibleName = title.Text;
        card.AccessibleRole = AccessibleRole.Grouping;
        card.Controls.AddRange([title, _cpu, _memory, _disk]);
        foreach (Control label in card.Controls)
        {
            label.Width = ContentWidth - card.Padding.Horizontal;
        }

        var stack = CreateStack();
        stack.Controls.AddRange([_quickCleanButton, _gameModeButton, _result, card, open]);
        Controls.Add(stack);

        _statusTimer.Tick += (_, _) => SampleStatus();
        _quickClean.PropertyChanged += OnQuickCleanChanged;
        _gameMode.PropertyChanged += OnGameModeChanged;
        UpdateQuickClean();
        UpdateGameMode();
        SampleStatus();
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ClassStyle |= NativeMethods.CsDropShadow;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        NativeMethods.RequestRoundCorners(Handle);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        _statusTimer.Start();
        _quickCleanButton.Focus();
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        Close();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape)
        {
            e.Handled = true;
            Close();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _quickClean.PropertyChanged -= OnQuickCleanChanged;
            _gameMode.PropertyChanged -= OnGameModeChanged;
            _statusTimer.Dispose();
        }

        base.Dispose(disposing);
    }

    private void OnQuickCleanChanged(object? sender, PropertyChangedEventArgs e) => UpdateQuickClean();

    private void OnGameModeChanged(object? sender, PropertyChangedEventArgs e) => UpdateGameMode();

    private void UpdateGameMode()
    {
        _gameModeButton.Text = Loc.Get(_gameMode.IsActive ? "fab.game-mode-on" : "fab.game-mode");
        _gameModeButton.AccessibleName = _gameModeButton.Text;
    }

    private void UpdateQuickClean()
    {
        _quickCleanButton.Enabled = !_quickClean.IsRunning;
        _result.Text = _quickClean.LastResult;
        _result.Visible = !string.IsNullOrEmpty(_quickClean.LastResult);
    }

    private void SampleStatus()
    {
        var sample = _snapshot.Sample();
        _cpu.Text = $"{Loc.Get("fab.cpu")}  {sample.CpuPercent:N0}%";
        _memory.Text = $"{Loc.Get("fab.ram")}  {sample.MemoryPercent:N0}%";
        _disk.Text = sample.SystemDriveFreeBytes < 0 ? string.Empty : $"{Loc.Get("fab.disk")}  {Loc.Bytes(sample.SystemDriveFreeBytes)}";
        _disk.Visible = sample.SystemDriveFreeBytes >= 0;
    }

    private static FlowLayoutPanel CreateStack() => new()
    {
        FlowDirection = FlowDirection.TopDown,
        WrapContents = false,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        Margin = Padding.Empty,
    };

    private static Label CreateLabel(Color color) => new()
    {
        AutoSize = false,
        Width = ContentWidth,
        Height = 20,
        ForeColor = color,
        Margin = new Padding(0, 2, 0, 2),
        AutoEllipsis = true,
    };

    private Button CreateButton(string text, bool primary)
    {
        var button = new Button
        {
            Text = text,
            Width = ContentWidth,
            Height = 32,
            Margin = new Padding(0, 2, 0, 2),
            FlatStyle = FlatStyle.Flat,
            UseVisualStyleBackColor = false,
            BackColor = primary ? SystemColors.Highlight : _palette.Card,
            ForeColor = primary ? SystemColors.HighlightText : _palette.Foreground,
        };
        button.FlatAppearance.BorderColor = primary ? SystemColors.Highlight : Color.FromArgb(255, _palette.Stroke);
        return button;
    }
}
