namespace SsayCare.Core.Ports;

/// <summary>Çalışan süreçler hakkında salt okuma sorgu (ör. "tarayıcı açık mı?"). Süreç sonlandırma yeteneği bilinçli olarak yok.</summary>
public interface IProcessQuery
{
    /// <param name="imageName">Uzantısız görüntü adı, ör. <c>chrome</c>.</param>
    bool IsRunning(string imageName);

    /// <summary>Çalışan süreçlerin okunabilen tam yolları (artık taramasında "kullanımda" kanıtı). Varsayılan: boş.</summary>
    IReadOnlyList<string> GetExecutablePaths() => [];
}
