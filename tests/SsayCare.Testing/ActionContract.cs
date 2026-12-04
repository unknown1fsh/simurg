using SsayCare.Core.Actions;
using SsayCare.Core.Ports;

namespace SsayCare.Testing;

/// <summary>Kaydedilen her ISecureFileOps çağrısı; Analyze yan etkisizlik testleri için.</summary>
public sealed class RecordingFileOps : ISecureFileOps
{
    public List<string> Calls { get; } = [];

    public FileOpResult DeleteFile(string path, PathAuthorization authorization) => Record("delete", path);

    public FileOpResult MoveFile(string sourcePath, string destinationPath, PathAuthorization sourceAuthorization) => Record("move", sourcePath);

    public FileOpResult MoveOwnedFileInto(string ownedSourcePath, string destinationDirectory, string fileName, PathAuthorization destinationAuthorization) => Record("restore", ownedSourcePath);

    public FileOpResult DeleteEmptyDirectory(string path, PathAuthorization authorization) => Record("rmdir", path);

    private FileOpResult Record(string op, string path)
    {
        Calls.Add($"{op}:{path}");
        return new FileOpResult(FileOpStatus.Success, path);
    }
}

public sealed class ActionContractViolationException(string message) : Exception(message);

/// <summary>
/// Her IMaintenanceAction için zorunlu sözleşme kontrolleri (SAFETY.md §1). Modül testleri, eylemin yazma
/// yetenekli bağımlılıklarını bu kaydedicilerle kurarak çağırır.
/// </summary>
public static class ActionContract
{
    public static async Task AssertAnalyzeIsSideEffectFreeAsync(IMaintenanceAction action, AnalysisContext context, InMemoryRegistry writableRegistry, RecordingFileOps fileOps)
    {
        ArgumentNullException.ThrowIfNull(action);
        ArgumentNullException.ThrowIfNull(writableRegistry);
        ArgumentNullException.ThrowIfNull(fileOps);
        var registryWrites = writableRegistry.WriteCount;
        var fileCalls = fileOps.Calls.Count;

        var result = await action.AnalyzeAsync(context, new Progress<ActionProgress>(), CancellationToken.None);

        if (writableRegistry.WriteCount != registryWrites || fileOps.Calls.Count != fileCalls)
        {
            throw new ActionContractViolationException(
                $"{action.Descriptor.Id}: AnalyzeAsync performed {writableRegistry.WriteCount - registryWrites} registry write(s) and {fileOps.Calls.Count - fileCalls} file operation(s).");
        }

        if (result.Action != action.Descriptor.Id)
        {
            throw new ActionContractViolationException($"{action.Descriptor.Id}: analysis reports action '{result.Action}'.");
        }
    }
}
