using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using Windows.Storage;

namespace aniliberty.Helpers;

/// <summary>
/// Хранилище пользовательских настроек в JSON-файле. JSON — единственное
/// основное хранилище: он и читается, и пишется всегда.
///
/// Путь — <c>%LOCALAPPDATA%\%ApplicationDataPublisher%\%ApplicationDataProduct%\settings.json</c>,
/// он одинаков для упакованного и распакованного режимов. Это позволяет
/// настройкам переживать смену режима запуска и копироваться в резервную
/// копию обычным копированием файла.
///
/// Папка и файл создаются при первом чтении, даже если пользователь ещё
/// ничего не менял: иначе настройки существовали бы только в памяти, и было
/// бы неясно, куда они запишутся.
///
/// Издатель и продукт берутся из свойств проекта (<c>ApplicationDataPublisher</c>
/// и <c>ApplicationDataProduct</c> в <c>aniliberty.csproj</c>) через
/// <see cref="AssemblyMetadataAttribute"/>, поэтому путь не задваивается в коде.
///
/// Прежнее хранилище (<see cref="ApplicationData.LocalSettings"/>) использовало
/// бинарный <c>settings.dat</c> внутри пакета и бросало исключение в
/// распакованном режиме. Значения оттуда переносятся один раз — когда файла
/// ещё нет; дальше источником истины остаётся JSON.
/// </summary>
internal static class AppSettings
{
    private static readonly object Sync = new();

    private static readonly Lazy<AppDataPath> ResolvedPath = new(ResolveIdentity);

    private static AppSettingsData? _data;

    /// <summary>Папка настроек.</summary>
    internal static string SettingsDirectory => ResolvedPath.Value.Directory;

    /// <summary>Полный путь к файлу настроек.</summary>
    internal static string SettingsPath => ResolvedPath.Value.FilePath;

    public static string? GetSession()
    {
        return Data.SessionToken;
    }

    public static void SetSession(string? sessionToken)
    {
        Data.SessionToken = sessionToken;
        Save();
    }

    public static bool IsSessionActive()
    {
        return !string.IsNullOrEmpty(GetSession());
    }

    public static string GetVideoQuality()
    {
        return string.IsNullOrEmpty(Data.VideoQuality) ? "1080" : Data.VideoQuality;
    }

    public static void SetVideoQuality(string quality)
    {
        Data.VideoQuality = quality;
        Save();
    }

    /// <summary>
    /// Текущее содержимое настроек. При первом обращении читает файл с диска,
    /// а если файла нет — пробует перенести значения из старого хранилища.
    /// </summary>
    private static AppSettingsData Data
    {
        get
        {
            lock (Sync)
            {
                return _data ??= Load();
            }
        }
    }

    private static AppSettingsData Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                string json = File.ReadAllText(SettingsPath);

                if (JsonSerializer.Deserialize(json, AppSettingsJsonContext.Default.AppSettingsData) is { } loaded)
                {
                    return loaded;
                }

                Debugger.WriteLine($"файл настроек пуст: {SettingsPath}", DebuggerCategory.Settings);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Debugger.WriteLine($"не удалось прочитать настройки: {ex.GetType().Name}", DebuggerCategory.Settings);
        }

        AppSettingsData data = MigrateFromLocalSettings();

        // Сюда доходим, только если значения из файла получить не удалось:
        // файла нет, он пуст или повреждён. JSON — основное хранилище, поэтому
        // создаём папку и файл сразу, при первом чтении: тогда настройки
        // не остаются «в никуда» и повреждённый файл будет перезаписан.
        WriteToDisk(data);

        return data;
    }

    /// <summary>
    /// Переносит значения из <see cref="ApplicationData.LocalSettings"/>.
    /// В распакованном режиме обращение бросает исключение — это ожидаемо,
    /// тогда просто возвращаются настройки по умолчанию.
    /// </summary>
    private static AppSettingsData MigrateFromLocalSettings()
    {
        var data = new AppSettingsData();

        try
        {
            ApplicationDataContainer settings = ApplicationData.Current.LocalSettings;

            if (settings.Values["sessionToken"] is string sessionToken && !string.IsNullOrEmpty(sessionToken))
            {
                data.SessionToken = sessionToken;
            }

            if (settings.Values["videoQuality"] is string videoQuality && !string.IsNullOrEmpty(videoQuality))
            {
                data.VideoQuality = videoQuality;
            }

            if (data.SessionToken is not null || data.VideoQuality is not null)
            {
                Debugger.WriteLine("настройки перенесены из LocalSettings", DebuggerCategory.Settings);
            }
        }
        catch (Exception ex)
        {
            // Распакованный режим: LocalSettings недоступен, это нормально.
            Debugger.WriteLine($"LocalSettings недоступны: {ex.GetType().Name}", DebuggerCategory.Settings);
        }

        return data;
    }

    /// <summary>
    /// Собирает путь по идентичности, зашитой в сборку из csproj.
    /// Если метаданных нет (например, сборка сделана не через проект),
    /// издатель помечается как неизвестный, а продуктом становится имя
    /// сборки — приложение продолжает работать, но путь явно сигналит
    /// о сломанной конфигурации проекта.
    /// </summary>
    private static AppDataPath ResolveIdentity()
    {
        string publisher = ReadMetadata("ApplicationDataPublisher");
        string product = ReadMetadata("ApplicationDataProduct");

        if (publisher.Length == 0 || product.Length == 0)
        {
            Debugger.WriteLine("ApplicationData* не заданы в csproj, путь настроек по умолчанию", DebuggerCategory.Settings);

            if (publisher.Length == 0)
            {
                publisher = "Unknown";
            }

            if (product.Length == 0)
            {
                product = Assembly.GetExecutingAssembly().GetName().Name ?? "app";
            }
        }

        // Сегменты пути не должны выводить за пределы %LOCALAPPDATA%.
        publisher = SanitizeSegment(publisher);
        product = SanitizeSegment(product);

        string directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            publisher,
            product);

        return new AppDataPath(directory, Path.Combine(directory, "settings.json"));
    }

    private static string ReadMetadata(string key)
    {
        return Assembly.GetExecutingAssembly()
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == key)
            ?.Value
            ?.Trim()
            ?? string.Empty;
    }

    private static string SanitizeSegment(string value)
    {
        char[] invalid = Path.GetInvalidFileNameChars();

        var chars = value.Select(c => Array.IndexOf(invalid, c) >= 0 ? '_' : c).ToArray();
        string cleaned = new string(chars).Trim().TrimEnd('.');

        return cleaned.Length == 0 ? "_" : cleaned;
    }

    private static void Save()
    {
        lock (Sync)
        {
            if (_data is null)
            {
                return;
            }

            WriteToDisk(_data);
        }
    }

    /// <summary>
    /// Записывает настройки на диск, создавая папку при необходимости.
    /// Вызывается и при явном изменении настроек, и при первом чтении, чтобы
    /// файл появлялся сразу и был основным источником значений.
    /// </summary>
    private static void WriteToDisk(AppSettingsData data)
    {
        string tempPath = SettingsPath + ".tmp";

        try
        {
            Directory.CreateDirectory(SettingsDirectory);

            string json = JsonSerializer.Serialize(data, AppSettingsJsonContext.Default.AppSettingsData);
            File.WriteAllText(tempPath, json);

            // Перемещение поверх существующего файла атомарно на NTFS:
            // сбой на этом шаге не оставит наполовину записанный файл.
            File.Move(tempPath, SettingsPath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Debugger.WriteLine($"не удалось сохранить настройки: {ex.GetType().Name}", DebuggerCategory.Settings);

            try
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }
            }
            catch (Exception cleanupEx) when (cleanupEx is IOException or UnauthorizedAccessException)
            {
                Debugger.WriteLine($"не удалось удалить временный файл: {cleanupEx.GetType().Name}", DebuggerCategory.Settings);
            }
        }
    }

    /// <summary>Вычисленный путь к настройкам: папка и файл.</summary>
    private sealed record AppDataPath(string Directory, string FilePath);
}
