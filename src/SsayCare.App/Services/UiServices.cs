namespace SsayCare.App.Services;

/// <summary>Onay ve bilgi diyalogları; ViewModel'ler pencere görmez (testte sahte uygulanır).</summary>
public interface IDialogService
{
    bool Confirm(string message);

    /// <summary>Kullanıcının seçtiği dosyalar; vazgeçerse boş.</summary>
    IReadOnlyList<string> PickFiles() => [];
}

/// <summary>Windows ayar sayfası bağlantılarını açar. Yalnızca <see cref="Core.Reports.RemedyLinks"/> izin verdiyse çağrılır.</summary>
public interface ISettingsLinkLauncher
{
    bool Open(string uri);
}
