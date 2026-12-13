using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Windows.Storage;

namespace aniliberty.Helpers;

/// <summary>
/// Хранилище пользовательских настроек в JSON-файле. JSON — единственное
/// основное хранилище: он и читается, и пишется всегда.
///
/// Каталог выбирается по факту возможности записи, а не по режиму запуска:
/// <list type="number">
/// <item><c>%LOCALAPPDATA%\Packages\&lt;family name&gt;\LocalState\%ApplicationDataProduct%</c> — упакованный режим;</item>
/// <item><c>%LOCALAPPDATA%\%ApplicationDataPublisher%\%ApplicationDataProduct%</c> — распакованный режим;</item>
/// <item>каталог приложения с exe — если оба пути недоступны.</item>
/// </list>
///
/// Перебор вынужденный: на машинах, где упакованный процесс лишён package SID,
/// запись запрещена не только в обычный AppData, но и в <c>LocalState</c>,
/// поэтому решение принимается пробной записью, а не по признаку упаковки.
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

    /// <summary>
    /// Готовит хранилище к работе: читает настройки (при первом обращении это
    /// создаёт папку и файл). Вызывается на старте приложения, чтобы файл
    /// появлялся сразу, а не после первого обращения к настройкам в UI.
    /// </summary>
    internal static void Initialize()
    {
        _ = Data;
    }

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

        string directory = ResolveSettingsDirectory(publisher, product);

        return new AppDataPath(directory, Path.Combine(directory, "settings.json"));
    }

    /// <summary>
    /// Выбирает каталог настроек. Порядок кандидатов — от пользовательского
    /// профиля к каталогу приложения; берётся первый, куда запись реально
    /// проходит.
    ///
    /// <c>ApplicationData.Current.LocalFolder</c> намеренно не используется:
    /// путь к <c>LocalState</c> собирается по package family name из
    /// kernel32, без WinRT, — так решение не зависит от состояния
    /// WinRT-активации.
    /// </summary>
    private static string ResolveSettingsDirectory(string publisher, string product)
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        // Кандидаты в порядке предпочтения. Каталогом настроек становится первый,
        // в который реально удаётся записать: в упакованном режиме обычный
        // AppData закрыт, а LocalState пакета — доступен; в распакованном
        // наоборот. Порядок проверяется пробной записью, а не по признаку
        // упаковки, потому что одной лишь идентичности пакета для вывода
        // «запись разрешена» недостаточно.
        var candidates = new List<string>(3);

        if (TryGetPackageFamilyName(out string? familyName))
        {
            candidates.Add(Path.Combine(localAppData, "Packages", familyName, "LocalState", product));
        }

        candidates.Add(Path.Combine(localAppData, publisher, product));

        foreach (string candidate in candidates)
        {
            if (CanWriteTo(candidate))
            {
                Debugger.WriteLine($"каталог настроек: {candidate}", DebuggerCategory.Settings);
                return candidate;
            }
        }

        // Запись запрещена везде — работаем из каталога приложения, чтобы
        // настройки хотя бы сохранялись между запусками на этой машине, и
        // явно сообщаем об этом в лог.
        Debugger.WriteLine("каталоги AppData недоступны, настройки в каталоге приложения", DebuggerCategory.Settings);
        return Path.Combine(AppContext.BaseDirectory, product);
    }

    /// <summary>
    /// Возвращает package family name, если приложение запущено упакованным.
    ///
    /// Проверка опирается на <c>GetCurrentPackageFamilyName</c> из
    /// kernel32: она не требует WinRT и на распакованном приложении просто
    /// возвращает <c>APPMODEL_ERROR_NO_PACKAGE</c>.
    /// </summary>
    private static bool TryGetPackageFamilyName([NotNullWhen(true)] out string? familyName)
    {
        familyName = null;

        try
        {
            const int ErrorInsufficientBuffer = 122;
            const int InitialBufferLength = 256;

            var buffer = new StringBuilder(InitialBufferLength);
            int length = buffer.Capacity;

            if (GetCurrentPackageFamilyName(ref length, buffer) == 0)
            {
                familyName = buffer.ToString();
                return !string.IsNullOrEmpty(familyName);
            }

            if (Marshal.GetLastWin32Error() == ErrorInsufficientBuffer)
            {
                buffer = new StringBuilder(length);
                if (GetCurrentPackageFamilyName(ref length, buffer) == 0)
                {
                    familyName = buffer.ToString();
                    return !string.IsNullOrEmpty(familyName);
                }
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // Старые версии Windows без этого экспорта — считаем распакованным.
        }

        return false;
    }

    /// <summary>
    /// Проверяет, что в каталог можно писать: создаёт его и пробный файл.
    /// Удаление пробы тоже проверяется — в упакованном режиме MSIX может
    /// запретить отдельные операции, и тогда каталог считается непригодным.
    /// </summary>
    private static bool CanWriteTo(string directory)
    {
        string probe = Path.Combine(directory, ".write-probe");

        try
        {
            Directory.CreateDirectory(directory);
            File.WriteAllText(probe, string.Empty);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            return false;
        }

        try
        {
            File.Delete(probe);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Файл остался — не критично, лишь бы запись работала.
            Debugger.WriteLine($"пробный файл не удалён: {ex.GetType().Name}", DebuggerCategory.Settings);
        }

        return true;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern int GetCurrentPackageFamilyName(ref int packageFamilyNameLength, StringBuilder packageFamilyName);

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

            // Обычный путь: пишем во временный файл и атомарно подменяем
            // целевой. В упакованном приложении MSIX перехватывает
            // переименование файла и File.Move падает с отказом доступа,
            // поэтому при сбое пишем сразу в целевой файл.
            try
            {
                File.WriteAllText(tempPath, json);
                File.Move(tempPath, SettingsPath, overwrite: true);
            }
            catch (Exception moveEx) when (moveEx is IOException or UnauthorizedAccessException)
            {
                Debugger.WriteLine($"атомарная замена недоступна: {moveEx.GetType().Name}", DebuggerCategory.Settings);

                File.WriteAllText(SettingsPath, json);
            }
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
