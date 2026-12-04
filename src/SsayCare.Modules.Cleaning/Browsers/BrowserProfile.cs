namespace SsayCare.Modules.Cleaning.Browsers;

public enum BrowserEngine
{
    Chromium,
    Gecko,
}

/// <param name="Id">Bulgu kimliğinde kullanılan kısa ad (ör. <c>chrome</c>).</param>
/// <param name="ProfileKey">Bulgu kimliğine uygun, profil başına benzersiz parça.</param>
/// <param name="CacheDirectory">Önbelleğin bulunduğu dizin (Opera/Firefox'ta profil dizininden farklıdır).</param>
public sealed record BrowserProfile(
    string Id,
    string Name,
    string ProcessName,
    BrowserEngine Engine,
    string ProfileName,
    string ProfileKey,
    string ProfileDirectory,
    string CacheDirectory);
