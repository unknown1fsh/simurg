using System.Windows;
using System.Windows.Controls;
using SsayCare.App.ViewModels;

namespace SsayCare.App.Views;

public partial class SetupWizardWindow
{
    public SetupWizardWindow(SetupWizardViewModel viewModel)
    {
        DataContext = viewModel;
        InitializeComponent();
        viewModel.Finished += (_, _) => Close();
    }

    /// <summary>Windows diline uyan seçenek klavye odağını alır: Enter ile doğrudan seçilir.</summary>
    private void OnLanguageOptionLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: LanguageOption { IsSuggested: true } } button)
        {
            button.Focus();
        }
    }
}
