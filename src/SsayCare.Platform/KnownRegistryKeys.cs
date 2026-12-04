using SsayCare.Core.Registry;

namespace SsayCare.Platform;

public static class KnownRegistryKeys
{
    public static RegistryKeyPath WindowsNtCurrentVersion { get; } =
        new(RegistryRoot.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion");

    public static RegistryKeyPath SystemRestore { get; } =
        new(RegistryRoot.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore");

    public static RegistryKeyPath SystemRestorePolicy { get; } =
        new(RegistryRoot.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows NT\SystemRestore");

    public static RegistryKeyPath OneDriveAccounts { get; } =
        new(RegistryRoot.CurrentUser, @"Software\Microsoft\OneDrive\Accounts");
}
