using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using SsayCare.Client.Setup;
using SsayCare.Localization;

namespace SsayCare.Uninstaller;

internal static partial class Program
{
    private const uint MbOk = 0x0;
    private const uint MbYesNo = 0x4;
    private const uint MbIconError = 0x10;
    private const uint MbIconQuestion = 0x20;
    private const uint MbDefButton2 = 0x100;
    private const int IdYes = 6;
    private const int ErrorCancelled = 1223;

    [STAThread]
    private static int Main()
    {
        var title = Loc.Get("uninstaller.title");
        if (MessageBox(IntPtr.Zero, Loc.Get("uninstaller.confirm"), title, MbYesNo | MbIconQuestion | MbDefButton2) != IdYes)
        {
            return 1;
        }

        var command = UninstallCommandResolver.ForThisPc();
        if (command is null)
        {
            MessageBox(IntPtr.Zero, Loc.Get("uninstaller.not-found"), title, MbOk | MbIconError);
            return 2;
        }

        try
        {
            // Çalışma klasörü kurulum klasörü olmasın: kaldırıcı o klasörü silerken açık tutulmamalı.
            using var process = Process.Start(new ProcessStartInfo(command.FileName, command.Arguments)
            {
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = Path.GetTempPath(),
            });
            return 0;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            return 1;
        }
        catch (Win32Exception ex)
        {
            MessageBox(IntPtr.Zero, Loc.Format("uninstaller.failed", ex.Message), title, MbOk | MbIconError);
            return 3;
        }
    }

    [LibraryImport("user32.dll", EntryPoint = "MessageBoxW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int MessageBox(IntPtr owner, string text, string caption, uint type);
}
