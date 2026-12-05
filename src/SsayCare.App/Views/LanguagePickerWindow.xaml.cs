using System.Windows;
using System.Windows.Controls;
using SsayCare.App.ViewModels;

namespace SsayCare.App.Views;

public partial class LanguagePickerWindow
{
    public LanguagePickerWindow(LanguagePickerViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
        viewModel.Completed += (_, _) => Close();
    }

    /// <summary>Windows diline uyan seçenek klavye odağını alır: Enter ile doğrudan seçilir.</summary>
    private void OnOptionLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: LanguageOption { IsSuggested: true } } button)
        {
            button.Focus();
        }
    }
}
