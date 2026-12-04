using System.Text.Json;
using System.Text.Json.Serialization;

namespace SsayCare.Ipc.Protocol;

/// <summary>
/// Kaynak üretimli IPC serileştirmesi. Bilinmeyen alanlar reddedilir (şema dışı girdi = ret); derinlik sınırlıdır.
/// </summary>
[JsonSourceGenerationOptions(
    UseStringEnumConverter = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    MaxDepth = 32)]
[JsonSerializable(typeof(IpcMessage))]
[JsonSerializable(typeof(Core.Reports.Report))]
public sealed partial class IpcJsonContext : JsonSerializerContext
{
    public static byte[] Serialize(IpcMessage message) => JsonSerializer.SerializeToUtf8Bytes(message, Default.IpcMessage);

    public static IpcMessage Deserialize(ReadOnlySpan<byte> payload)
    {
        try
        {
            return JsonSerializer.Deserialize(payload, Default.IpcMessage) ?? throw new IpcProtocolException("Empty message.");
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or ArgumentException or Core.Exceptions.SsayCareException)
        {
            // Model doğrulama hataları (ör. geçersiz ActionId) dahil, tümü protokol ihlalidir.
            throw new IpcProtocolException($"Malformed message: {ex.Message}");
        }
    }
}
