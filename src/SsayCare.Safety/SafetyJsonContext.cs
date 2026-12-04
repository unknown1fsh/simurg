using System.Text.Json.Serialization;
using SsayCare.Safety.RegistryBackup;

namespace SsayCare.Safety;

[JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
[JsonSerializable(typeof(RegistrySnapshot))]
internal sealed partial class SafetyJsonContext : JsonSerializerContext;
