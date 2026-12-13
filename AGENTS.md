# AGENTS.md

Правила для ИИ-агентов и контрибьюторов. Прочитай целиком перед первой правкой.

## Что это за проект

AniLiberty — десктопное приложение для просмотра аниме: каталог, недавние релизы,
плеер на Flyleaf/FFmpeg. Стек: C# + WinUI 3 (Windows App SDK), один проект
`aniliberty/aniliberty.csproj`, решение `aniliberty.slnx`. Целевой фреймворк
`net10.0-windows10.0.26100.0`, минимум — Windows 10 1809. Интерфейс на русском
(`DefaultLanguage` = `ru-ru`).

## Быстрый старт

Собирай MSBuild из Visual Studio (`MSBuild.exe`), а не `dotnet build` — проект WinUI + MSIX:

```powershell
# восстановление пакетов
msbuild aniliberty/aniliberty.csproj -t:Restore -p:Configuration=Debug -p:Platform=x64 -p:RuntimeIdentifier=win-x64

# сборка
msbuild aniliberty/aniliberty.csproj -t:Build -p:Configuration=Debug -p:Platform=x64 -p:RuntimeIdentifier=win-x64
```

Проверено локально: Debug x64 собирается с первого раза после restore (0 ошибок).

- Платформы: `x86`, `x64`, `ARM64`. `Platform` и `RuntimeIdentifier` (`win-x64`, …) должны быть согласованы.
- Release по умолчанию включает `PublishReadyToRun` и `PublishTrimmed`. Публикация требует restore с теми же свойствами, иначе падает `NETSDK1094`:

```powershell
msbuild aniliberty/aniliberty.csproj -t:Restore -p:Configuration=Release -p:Platform=x64 `
  -p:RuntimeIdentifier=win-x64 -p:PublishReadyToRun=true -p:PublishTrimmed=true
msbuild aniliberty/aniliberty.csproj -t:Publish -p:Configuration=Release -p:Platform=x64 `
  -p:RuntimeIdentifier=win-x64 -p:SelfContained=true -p:PublishReadyToRun=true -p:PublishTrimmed=true
```

- CI собирает Release с `/p:PublishTrimmed=false`, поэтому trim-ошибки локально всплывут, а в CI — нет. Правки с рефлексией и сериализацией проверяй publish-ем.
- Запуск — из Visual Studio профилями `aniliberty (Package)` / `aniliberty (Unpackaged)` (`Properties/launchSettings.json`). Сборка MSIX требует `aniliberty/aniliberty_TemporaryKey.pfx`.
- Тестов в репозитории нет. Не добавляй тестовые фреймворки без запроса.

### Предупреждения: базовая линия

Сборка проходит, но шумит ~130 предупреждений. Не «чини» их попутно и не пытайся свести к нулю — это отдельная задача.

| Код | Сколько | Причина |
| --- | --- | --- |
| `CS8618` | ~100 | DTO без `required`/инициализаторов: свойства заполняет десериализатор |
| `CS8600/8602/8603/8604` | ~30 | Непроверенные `null` в code-behind и `Type.GetType` |
| `WMC1506` | 7 | `x:Bind Mode=OneWay` на свойствах без уведомлений |
| `MVVMTK0045` | 2 | `[ObservableProperty]` на поле вместо partial-свойства (AOT/WinRT) |
| `CS0108` | 1 | `ReleaseCatalog.EpisodesTotal` перекрывает свойство базового класса |

Правило: новое предупреждение — регресс, его не оставляют. Новый код для DTO пиши так, чтобы `CS8618` не появлялся: `= string.Empty;`, `required` или nullable-тип (`string?`, `List<T>?`), если поле в ответе может отсутствовать.

### Тримминг

`Publish` с `PublishTrimmed=true` проходит, но даёт 36 trim-предупреждений (`IL2026`, `IL2104`, `IL2057`). Три из них — в нашем коде и важны:

- `Api/Client.cs` — `JsonSerializer.Deserialize<T>`/`Serialize<T>` без source generation. Добавляя DTO, помни: reflection-сериализация под триммингом рискованна.
- `MainWindow.xaml.cs` — `Type.GetType(tag)` для навигации (код `IL2057`): имена страниц не видны триммеру.
- `Helpers/HttpService.cs` — `JsonSerializer.Deserialize<ErrorResponse>`.

Не глуши эти предупреждения через `NoWarn` или `<TrimmerRootAssembly>` без обсуждения. Если трогаешь сериализацию или навигацию — проверяй publish, а не только Debug.

## Карта репозитория

| Путь | Назначение |
| --- | --- |
| `aniliberty/Api/` | HTTP-клиент (`Client.cs`), DTO (`Data/`), запросы/ответы, `ApiException`, `Static.cs` для URL статики |
| `aniliberty/Pages/` | Страницы WinUI (`Recent`, `Catalog`, `Release`, `Player`, `Settings`, `SignIn`, `Account`, `Favourites`) |
| `aniliberty/Pages/Models/`, `Pages/Helpers/` | ViewModel каталога, источники данных, конвертеры страниц |
| `aniliberty/Helpers/` | `HttpService`, `AppSettings`, `Debugger`, `TitleBarHelper`, `CursorHelper` |
| `aniliberty/Helpers/Xaml/` | Конвертеры значений и словари стилей, подключаемые в `App.xaml` |
| `aniliberty/Common/` | Мелкие утилиты (атрибут строкового значения enum и его чтение) |
| `aniliberty/Flyleaf/` | Вендорные бинарники FFmpeg и плагинов Flyleaf (не исходники) |
| `aniliberty/Assets/` | Иконки, плитки, плейсхолдеры постеров |
| `.github/workflows/` | `ci.yml` — сборка x64 на PR; `release.yml` — MSIX по тегу `v*` |

## Правила C#

- `Nullable` включён. Не подавляй предупреждения через `!` без причины; учитывай, что поля DTO могут отсутствовать в ответе.
- Новые файлы — file-scoped namespace, отступ 4 пробела, скобки на отдельной строке, `using` в начале файла.
- Видимость по умолчанию `internal` (как в `Api/`); `public` — только для страниц WinUI и типов, реально используемых в XAML.
- Имена: приватные поля `_camelCase`, локальные переменные и параметры `camelCase`, свойства и методы `PascalCase`.
- Асинхронность: `async Task`, `async void` — только для обработчиков событий UI. Не делай `async void OnNavigatedTo`: вынеси загрузку в отдельный `async Task` метод.
- Обновления UI из колбэков плеера и фоновых задач — через `DispatcherQueue.TryEnqueue`.
- Логи — `Debugger.WriteLine(message, DebuggerCategory.X)` из `Helpers`, не `System.Diagnostics.Debug` напрямую. Категорию выбирай по месту: `API`, `Navigation`, `Settings`, `App`, `Player`.
- Комментарии и пользовательские строки — на русском; сообщения логов — короткие.
- Не вводить DI-контейнер, шину сообщений и прочие слои без запроса. Текущий паттерн — прямые `new Client()` и code-behind.
- Для новой логики предпочитай CommunityToolkit.Mvvm: `[RelayCommand]`, `[ObservableProperty]`. В WinUI 3 объявляй свойство как `public partial bool IsLoading { get; set; }` с `[ObservableProperty]`, а не приватное поле — иначе получишь `MVVMTK0045` (несовместимость с AOT/WinRT). Пример — `Pages/Models/CatalogViewModel.cs`.
- Тривиальные страницы можно оставить в code-behind, сложную логику — в ViewModel.
- Не рефактори чужие страницы «попутно»: диф должен быть минимальным и по задаче.

## Правила XAML

- Привязки — `x:Bind`; `{Binding}` — только там, где `x:Bind` невозможен (например, поиск по `ElementName` внутри шаблона). Для изменяющихся значений явно указывай `Mode`.
- В каждом `DataTemplate` задавай `x:DataType`.
- Цвета — только `ThemeResource`, стили и конвертеры — `StaticResource`. Не хардкодь цвета в code-behind.
- Ресурсы страницы — в `Page.Resources`; общие стили — в `Helpers/Xaml/*.xaml`, подключай их в `App.xaml` через `MergedDictionaries`.
- Новые конвертеры — в `Helpers/Xaml/`, реализация `IValueConverter`, имя `*Converter`.
- Для списочных страниц используй те же контролы, что уже есть на странице (`ItemsView` с `Layout`, `ScrollView`), а не смешивай с `ListView` без необходимости.

## Слой API

- Сетевые вызовы — только через `Api/Client.cs` и `Helpers/HttpService.cs`. В страницах не создавай `HttpClient`.
- DTO — простые классы с `[JsonPropertyName]`, повторяющим snake_case-имена полей API. Вложенность каталога (`Api/Data/...`) повторяет структуру ответа.
- Ответ обязательно проверяй через `HttpResponse.Validate()`; ошибки приходят как `ApiException(message, code)` — лови её на странице и показывай через `InfoBar`.
- URL статики собирай через `Static.ToFullUrl(...)`, а не конкатенацией строк.
- Добавляя файл в `Api/Data/Releases/`, сверяйся с `git status`: корневой `.gitignore` содержит правило `[Rr]eleases/`, а в `aniliberty/.gitignore` есть исключения для этой папки. Файл должен попасть в коммит.

## Навигация

- Переходы — только `App.MainWindow.Navigate(typeof(XxxPage), parameter)`.
- Пункт меню в `MainWindow.xaml` должен иметь `Tag`, равный полному имени типа в текущем namespace (`aniliberty.Pages.XxxPage`). Тег, не совпадающий с типом, ломает переход.
- `PlayerPage` ожидает параметр `PlayerData`. При отсутствии или неверном параметре — `App.MainWindow.TryGoBack()`.
- Страницы с тяжёлой загрузкой показывают прогресс (`LoaderBar`/`ProgressRing`) и прячут его в `finally`.

## Плеер и нативные зависимости

- `aniliberty/Flyleaf/` — вендорные бинарники FFmpeg и плагинов Flyleaf. Не редактируй, не пересобирай и не перемещай; они копируются в output правилом `Content Include="Flyleaf\**\*.*"`.
- `Engine.Start()` вызывается один раз в `App` и должен выполниться до создания плеера. Не переноси инициализацию.
- `PlayerPage` владеет `Player`: освобождай (`Dispose`) при уходе со страницы и не оставляй подписок на события.

## Настройки и состояние

- Пользовательские настройки — только через `Helpers/AppSettings.cs`. Он хранит их в JSON-файле `settings.json`, а не в `ApplicationData.LocalSettings`: тот работает лишь у упакованного приложения и пишет нечитаемый бинарный файл.
- Каталог настроек выбирается **пробной записью**, а не по режиму запуска. Кандидаты по порядку:
  1. `%LOCALAPPDATA%\Packages\<package family name>\LocalState\<ApplicationDataProduct>` — упакованный режим;
  2. `%LOCALAPPDATA%\<ApplicationDataPublisher>\<ApplicationDataProduct>` — распакованный режим;
  3. каталог приложения рядом с `.exe` — если оба пути недоступны.
  Берётся первый, куда запись реально проходит; выбор пишется в лог категории `Settings`.
- Перебор, а не одно условие, нужен из-за особенности окружения: у упакованного процесса может отсутствовать package SID в токене, и тогда ОС блокирует запись и в `LocalState`, и в обычный AppData. Не «упрощай» это до проверки `Package.Current` или `ApplicationData.Current.LocalFolder`: обе не дают ответа о правах на запись, а вторая к тому же падает при сломанной WinRT-активации.
- Издатель и продукт в пути задаются свойствами `ApplicationDataPublisher` / `ApplicationDataProduct` в `aniliberty.csproj` и попадают в сборку через `AssemblyMetadataAttribute`. Не дублируй их строками в коде: меняй свойство в проекте.
- Новые настройки добавляй свойством в `AppSettingsData` и парой методов-обёрток в `AppSettings`, а не строковым ключом по коду. Старые ключи из `LocalSettings` переносятся автоматически при первом чтении файла.
- Запись не должна полагаться на атомарное переименование: в упакованном режиме `File.Move` может падать с отказом доступа, поэтому `WriteToDisk` при сбое пишет целевой файл напрямую. Учитывай это, меняя логику сохранения.
- Файл настроек создаётся при первом чтении (`AppSettings.Initialize()` вызывается из `App.OnLaunched`), а не только при первом изменении настройки.
- При чтении настроек учитывай отсутствие значения (свойство может быть `null`), проверяй сессию через `IsSessionActive()`.
- Сериализация — только через source-generated контекст `AppSettingsJsonContext`. Reflection-сериализация даёт `IL2026` под `PublishTrimmed` (в Release включён по умолчанию).

## Локализация

Цель проекта — вынести UI-строки в ресурсы. Сейчас в `aniliberty/` **нет** `.resw` и `x:Uid`, все строки захардкожены — это технический долг, а не образец для подражания.

- Новые пользовательские строки в XAML оформляй через `x:Uid` + запись в `Strings/<lang>/Resources.resw`, а не текстом в разметке.
- Новые строки в коде бери из `ResourceLoader` (или `ResourceManager`), а не литералом в `TextBlock.Text` / `Content`.
- Пока файла ресурсов нет, первая задача, добавляющая строку, должна завести `aniliberty/Strings/ru-ru/Resources.resw` и подключить его в проекте.
- Ключи — `PascalCase` с префиксом страницы: `ReleasePage_PlayButton`, `Catalog_LoadMore`.
- Не переводить существующие строки «попутно»: перенос старых строк в ресурсы — отдельная задача. Новый код обязан быть уже локализуемым.

## Чего не делать

- Не менять `Package.appxmanifest` (`Identity`, `Publisher`, capabilities) и `app.manifest` без явной просьбы.
- Не массово переводить существующие строки в `.resw` без запроса: новый код локализуем (см. раздел «Локализация»), старый — отдельная задача.
- Не обновлять версии NuGet-пакетов и не добавлять новые пакеты без запроса: NuGet-обновления в проекте ручные (Dependabot для NuGet отключён).
- Не трогать сгенерированное: `bin/`, `obj/`, `AppPackages/`.
- Не менять кодировку существующих файлов иначе как приведением к UTF-8. Все текстовые файлы репозитория уже переведены в UTF-8; `.cs` — с BOM, `.xaml`/`.json`/`.md`/`.yml` — без. Разъехавшуюся кодировку правь по правилам из `.editorconfig`, а не «как было в этом файле».
- Не коммитить секреты: `*.pfx`, пароли, токены. Подпись в CI — только через secrets.

## Готово, если

- Сборка x64 проходит без новых ошибок и предупреждений (сверяйся с базовой линией выше).
- Ничего не сломано для Release: self-contained, R2R и тримминг. Новая рефлексия — только с `DynamicallyAccessedMembers` или с явным исключением из тримминга.
- Новые UI-строки локализуемы (см. раздел «Локализация»); привязки компилируются.
- Диф минимален: без попутных переименований, переносов файлов и смены кодировки.

## Git и процесс

- Ветка на задачу от `main`, изменения — через PR в `main`; `ci.yml` соберёт x64 на `pull_request`.
- Сообщение коммита — осмысленное, на английском или русском, как в текущей истории; префиксы `fix:`/`feat:`/`ci:` приветствуются, но не обязательны.
- Релиз — пуш тега `v*`: `release.yml` собирает, подписывает MSIX и публикует GitHub Release.
- В PR перечисляй, что проверено вручную: сборка, запуск, пройденные экраны.
