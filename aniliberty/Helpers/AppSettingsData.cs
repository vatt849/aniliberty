using System.Text.Json.Serialization;

namespace aniliberty.Helpers;

/// <summary>
/// Содержимое файла настроек.
///
/// Класс намеренно плоский: настройки — это набор значений, а не дерево.
/// Пустые и отсутствующие поля трактуются как «значение по умолчанию»,
/// поэтому старый файл без нового ключа остаётся валидным.
/// </summary>
internal sealed class AppSettingsData
{
    /// <summary>
    /// Версия схемы файла. Нужна, чтобы будущие изменения формата можно было
    /// распознать и смигрировать, а не молча потерять настройки.
    /// </summary>
    [JsonPropertyName("version")]
    public int Version { get; set; } = CurrentVersion;

    [JsonPropertyName("sessionToken")]
    public string? SessionToken { get; set; }

    [JsonPropertyName("videoQuality")]
    public string? VideoQuality { get; set; }

    public const int CurrentVersion = 1;
}

/// <summary>
/// Контекст source-generated сериализации для <see cref="AppSettingsData"/>.
///
/// Reflection-сериализация даёт IL2026 под PublishTrimmed, который в Release
/// включён по умолчанию, поэтому используем генератор.
/// </summary>
[JsonSourceGenerationOptions(WriteIndented = true, IndentSize = 2)]
[JsonSerializable(typeof(AppSettingsData))]
internal sealed partial class AppSettingsJsonContext : JsonSerializerContext
{
}
