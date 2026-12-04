using System.ComponentModel;
using System.Windows.Controls;
using SsayCare.App.ViewModels;

namespace SsayCare.App.Views;

public partial class MainWindow
{
    private readonly ShellViewModel _shell;
    private bool _syncing;

    public MainWindow(ShellViewModel shell)
    {
        _shell = shell;
        DataContext = shell;
        InitializeComponent();
        SyncLists();
        shell.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShellViewModel.SelectedItem))
            {
                SyncLists();
            }
        };
    }

    /// <summary>Kapatma düğmesi uygulamadan çıkmaz, tray'e gizler; çıkış tray menüsünden.</summary>
    public bool AllowClose { get; set; }

    public void ShowAndActivate()
    {
        Show();
        if (WindowState == System.Windows.WindowState.Minimized)
        {
            WindowState = System.Windows.WindowState.Normal;
        }

        Activate();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!AllowClose)
        {
            e.Cancel = true;
            Hide();
        }

        base.OnClosing(e);
    }

    // İki liste (ana + Ayarlar) tek seçim gibi davranır; kaynak ShellViewModel.SelectedItem'dır.
    private void OnMainSelectionChanged(object sender, SelectionChangedEventArgs e) => Select(MainNav.SelectedItem as NavItem);

    private void OnFooterSelectionChanged(object sender, SelectionChangedEventArgs e) => Select(FooterNav.SelectedItem as NavItem);

    private void Select(NavItem? item)
    {
        if (!_syncing && item is not null)
        {
            _shell.SelectedItem = item;
        }
    }

    private void SyncLists()
    {
        _syncing = true;
        var selected = _shell.SelectedItem;
        MainNav.SelectedItem = selected is not null && _shell.Items.Contains(selected) ? selected : null;
        FooterNav.SelectedItem = selected is not null && _shell.FooterItems.Contains(selected) ? selected : null;
        _syncing = false;
    }
}
