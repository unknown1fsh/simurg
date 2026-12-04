using System.Runtime.InteropServices;
using WinClipboard = Windows.ApplicationModel.DataTransfer.Clipboard;

namespace SsayCare.Client.Shredding;

public sealed record ClipboardCleanResult(bool ContentCleared, bool HistoryCleared);

/// <summary>
/// İz silicinin pano adımı (CLAUDE.md §6.5). Panonun içeriği ve Win+V geçmişi Windows'un kendi API'siyle temizlenir;
/// sabitlenmiş geçmiş öğeleri Windows tarafından korunur. Kullanıcı oturumuna aittir, bu yüzden UI sürecinde çalışır.
/// UI iş parçacığından çağrılmalıdır (pano OLE/STA gerektirir).
/// </summary>
public static class ClipboardCleaner
{
    public static ClipboardCleanResult Clear()
    {
        var content = Try(WinClipboard.Clear);
        var history = false;
        try
        {
            history = WinClipboard.IsHistoryEnabled() && WinClipboard.ClearHistory();
        }
        catch (COMException)
        {
        }

        return new ClipboardCleanResult(content, history);
    }

    private static bool Try(Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (COMException)
        {
            return false;
        }
    }
}
