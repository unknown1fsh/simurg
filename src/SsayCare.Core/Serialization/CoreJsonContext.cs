using System.Text.Json.Serialization;
using SsayCare.Core.Changes;
using SsayCare.Core.Findings;
using SsayCare.Core.Safety;

namespace SsayCare.Core.Serialization;

/// <summary>Journal ve manifest dosyaları için kaynak üretimli (trimming uyumlu) JSON bağlamı.</summary>
[JsonSourceGenerationOptions(WriteIndented = false, UseStringEnumConverter = true)]
[JsonSerializable(typeof(ChangeRecord))]
[JsonSerializable(typeof(Gain))]
[JsonSerializable(typeof(QuarantineManifest))]
public sealed partial class CoreJsonContext : JsonSerializerContext;
