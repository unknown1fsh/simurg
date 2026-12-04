namespace SsayCare.App.Services;

/// <summary>Onay ve bilgi diyalogları; ViewModel'ler pencere görmez (testte sahte uygulanır).</summary>
public interface IDialogService
{
    bool Confirm(string message);
}
