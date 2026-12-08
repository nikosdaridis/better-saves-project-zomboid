using System.Text.Json.Serialization;
using BetterSaves.Domain;
using BetterSaves.Watching;

namespace BetterSaves.Configuration;

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    ReadCommentHandling = System.Text.Json.JsonCommentHandling.Skip,
    AllowTrailingCommas = true,
    UseStringEnumConverter = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(BetterSavesOptions))]
[JsonSerializable(typeof(BackupManifest))]
[JsonSerializable(typeof(WatcherStatus))]
internal sealed partial class BetterSavesJsonContext : JsonSerializerContext;
