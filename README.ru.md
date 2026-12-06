# Laveyana.Maui.UI

[English](README.md) | Русский

Переиспользуемая инфраструктура приложений, нативные контролы и платформенная интеграция для .NET MAUI 10.

Laveyana.Maui.UI объединяет области приложения, наблюдаемое состояние, фоновые задания и адаптивную навигацию окна с компонуемыми представлениями MAUI. Используйте Workspace целиком или отдельные компоненты; бизнес-правила, долговременное хранение и интеграцию жизненного цикла определяет приложение.

[NuGet](https://www.nuget.org/packages/Laveyana.Maui.UI/) · [Релизы](https://github.com/ivmu5/Laveyana.Maui.UI/releases) · [CI](https://github.com/ivmu5/Laveyana.Maui.UI/actions/workflows/verify.yml) · [MIT](LICENSE)

**Содержание:** [Возможности](#возможности) · [Установка](#установка) · [Быстрый старт](#быстрый-старт) · [Архитектура](#архитектура) · [Публичный API](#публичный-api) · [Жизненный цикл и ограничения](#жизненный-цикл-и-ограничения) · [Репозиторий и точки расширения](#репозиторий-и-точки-расширения) · [Тестирование и участие в разработке](#тестирование-и-участие-в-разработке) · [Документация и лицензия](#документация-и-лицензия)

## Возможности

- Создавайте нативные контролы, темы, настройки и адаптивные компоновки.
- Стройте многооконные Workspace с областями навигации, сохранением страниц, оверлеями и платформенным вводом.
- Генерируйте наблюдаемые модели; управляйте коллекциями, идентичностью сущностей и RAM-транзакциями.
- Координируйте фоновые задания, бюджеты ресурсов, очереди сохранения и уведомления о прогрессе.
- Используйте общие кадровые события, приостанавливайте скрытую отрисовку и собирайте необязательную локальную диагностику.

## Установка

Используйте проект .NET 10 MAUI с workloads для целевых платформ. Репозиторий собирается с Microsoft.Maui.Controls 10.0.120; согласуйте с ним зависимости MAUI приложения-потребителя.

| Пакет | Целевая платформа | Назначение |
| --- | --- | --- |
| [Laveyana.Maui.UI](https://www.nuget.org/packages/Laveyana.Maui.UI/) | `net10.0` | Общее ядро для MAUI Windows, Android, iOS и Mac Catalyst |
| [Laveyana.Maui.UI.Windows](https://www.nuget.org/packages/Laveyana.Maui.UI.Windows/) | `net10.0-windows10.0.19041.0` | Необязательный нативный заголовок и стиль уведомлений |
| [Laveyana.Maui.UI.Android](https://www.nuget.org/packages/Laveyana.Maui.UI.Android/) | `net10.0-android` | Необязательная интеграция экрана и окна Android; API 23+ |


```bash
dotnet add package Laveyana.Maui.UI
```

Подключайте платформенные пакеты только к соответствующим целевым платформам. Все три выпускаются совместно; используйте одну опубликованную версию. Номера следуют схеме `v.YY.MM.vv`, а не SemVer; глобальная версия 0 означает, что API может изменяться. Git-тег содержит префикс `v`, версия NuGet — нет.

<details>
<summary>Подключение пакетов в мультиплатформенном проекте</summary>

Ветка разработки содержит изменения подготовки V1, ещё не опубликованные на NuGet. Для интеграции используйте документацию опубликованной версии или зафиксированные исходники. Не распространяйте пакеты CI под прежним опубликованным номером. См. [готовность V1](docs/v1-release-readiness.md).

```xml
<!-- Example: use the same published version for all packages. -->
<PropertyGroup>
  <LaveyanaUiVersion>0.26.12.3</LaveyanaUiVersion>
</PropertyGroup>
<ItemGroup>
  <PackageReference Include="Laveyana.Maui.UI" Version="[$(LaveyanaUiVersion)]" />
  <PackageReference Include="Laveyana.Maui.UI.Windows"
                    Version="[$(LaveyanaUiVersion)]"
                    Condition="$([MSBuild]::GetTargetPlatformIdentifier('$(TargetFramework)')) == 'windows'" />
  <PackageReference Include="Laveyana.Maui.UI.Android"
                    Version="[$(LaveyanaUiVersion)]"
                    Condition="$([MSBuild]::GetTargetPlatformIdentifier('$(TargetFramework)')) == 'android'" />
</ItemGroup>
```

</details>

## Быстрый старт

В [руководстве по Showcase](docs/v1-integration.md) описаны минимальное приложение, пятизонная рабочая область, общие задания нескольких окон и включаемая локальная диагностика.

Для общих динамических ресурсов темы зарегистрируйте менеджер в MAUI builder через [`UseLaveyanaMauiUi`](src/Laveyana.Maui.UI/UiRegistration.cs). Приложение сохраняет существующую настройку шрифтов, сервисов и жизненного цикла.

```csharp
using Laveyana.Maui.UI;
using Laveyana.Maui.UI.Themes;

// MauiProgram.CreateMauiApp()
var builder = MauiApp.CreateBuilder();
builder.UseMauiApp<App>()
    .UseLaveyanaMauiUi(new UiThemeSettings
    {
        Mode = UiThemeMode.System,
        Preset = UiPalettePreset.Laveyana
    });
return builder.Build();
```

Подключите менеджер после инициализации ресурсов приложения (для приложения на XAML):

```csharp
using Laveyana.Maui.UI.Themes;

public partial class App : Application
{
    public App(UiThemeManager themes)
    {
        InitializeComponent();
        themes.Attach(this);
    }
}
```

Для навигации и компоновки в области окна см. [руководство по сервису навигации](docs/v1-navigation-service.md).

<details>
<summary>Самостоятельные контролы и темы окна</summary>

Вызовите `workspace.UseTheme(settings)`, чтобы задать цвета и типографику одного окна. В `FontFamily` можно передать имя зарегистрированного шрифта MAUI, а `TextScale` применяется вместе с системным масштабированием. Меню и уведомления используют те же ресурсы. Фабрики [`Ui`](src/Laveyana.Maui.UI/Controls/Ui.cs) возвращают представления MAUI. `Ui.Text(title, UiTextRole.SectionTitle)` использует размер своей роли. Для собственных представлений можно применять [`UiTypography`](src/Laveyana.Maui.UI/Design/UiTypography.cs) напрямую.

```csharp
using Laveyana.Maui.UI.Controls;
using Laveyana.Maui.UI.Design;
using Laveyana.Maui.UI.Fluent;

var typography = new UiTypography();
var title = Ui.Text("Documents").WithMargin(0, 8);
typography.Apply(title, UiTextRole.SectionTitle);

var count = Ui.Number("Page size", 10, 100, 25, step: 5);
var card = Ui.Card(Ui.Stack(8, title, count));

var grid = Ui.Cards(maximumColumns: 2, minimumColumnWidth: 280);
grid.SetCards([card, Ui.Card(Ui.Text("Recent documents"))]);
```

Назначьте полученную сетку содержимым страницы или добавьте в существующую компоновку. DI необязателен для самостоятельных компонентов и геометрических утилит; он не требуется для использования всей библиотеки.

</details>

## Архитектура

```text
MAUI application
  |-- Laveyana.Maui.UI
  |     |-- Core / Resources / Scheduling
  |     |-- State / Collections / Entities / Persistence
  |     |-- Windowing / Navigation / Input / Overlays
  |     `-- Themes / Controls / Notifications / Animation
  |-- Laveyana.Maui.UI.Windows --> Laveyana.Maui.UI
  `-- Laveyana.Maui.UI.Android --> Laveyana.Maui.UI

Laveyana.Maui.UI.Generators --> analyzers/dotnet/cs/
```

Необязательные нативные адаптеры зависят от переносимого пакета. Генератор Roslyn поставляется в основном пакете как анализатор, а не как четвёртый NuGet-пакет. Хранение и бизнес-логика остаются ответственностью приложения.

| Подсистема | Ответственность | Точки входа |
| --- | --- | --- |
| Core и задания | Области владеют сервисами и отменой; задания запрашивают кооперативные разрешения на ресурсы. | [`UiScope`](src/Laveyana.Maui.UI/Core/UiScope.cs), [`UiJobScheduler`](src/Laveyana.Maui.UI/Scheduling/UiJobScheduler.cs), [`UiResourceCoordinator`](src/Laveyana.Maui.UI/Resources/UiResourceCoordinator.cs) |
| Состояние и коллекции | Генерируемые модели публикуют ревизии в контексте владельца; коллекции предоставляют инкрементальные проекции. | [`UiStateOwner`](src/Laveyana.Maui.UI/State/UiStateOwner.cs), [`UiObservableCollection`](src/Laveyana.Maui.UI/State/Collections/UiObservableCollection.cs), [`UiCollectionView`](src/Laveyana.Maui.UI/State/Collections/UiCollectionView.cs) |
| Сущности и хранение | RAM-транзакции согласуют изменения моделей; хранилище и очередь сохранения учитывают изменённые сущности и подтверждения. | [`UiRamContext`](src/Laveyana.Maui.UI/State/Transactions/UiRamContext.cs), [`EntityStore`](src/Laveyana.Maui.UI/State/Entities/EntityStore.cs), [`UiQueuedEntitySaver`](src/Laveyana.Maui.UI/State/Persistence/UiQueuedEntitySaver.cs) |
| Рабочая область и страницы | Профили окна размещают типизированные секции; презентер управляет компонентами и секциями страниц. | [`UiWorkspaceBuilder`](src/Laveyana.Maui.UI/Windowing/UiWorkspaceBuilder.cs), [`UiWorkspaceWindow`](src/Laveyana.Maui.UI/Windowing/UiWorkspaceWindow.cs), [`UiPageLifecyclePresenter`](src/Laveyana.Maui.UI/Navigation/Lifecycle/UiPageLifecyclePresenter.cs) |
| Навигация и ввод | Сервис окна последовательно исполняет управляемые команды областей и маршрутизатора ввода. | [`UiNavigationService`](src/Laveyana.Maui.UI/Navigation/Runtime/UiNavigationService.cs), [`UiNavigationScope`](src/Laveyana.Maui.UI/Navigation/Runtime/UiNavigationScope.cs), [`UiInputRouter`](src/Laveyana.Maui.UI/Input/UiInputRouter.cs) |
| Оверлеи и уведомления | Хосты окна отображают меню, диалоги и ограниченное число карточек заданий и сообщений. | [`UiOverlayHost`](src/Laveyana.Maui.UI/Overlays/UiOverlayHost.cs), [`UiNotificationHost`](src/Laveyana.Maui.UI/Notifications/UiNotificationHost.cs), [`UiJobNotificationAdapter`](src/Laveyana.Maui.UI/Notifications/UiJobNotificationAdapter.cs) |
| Оформление и контролы | Темы и типографика настраивают нативные представления; контролы и компоновки объединяют их. | [`UiThemeManager`](src/Laveyana.Maui.UI/Themes/UiThemeManager.cs), [`Ui`](src/Laveyana.Maui.UI/Controls/Ui.cs), [`UiVirtualList`](src/Laveyana.Maui.UI/Layout/UiVirtualList.cs) |
| Отрисовка и диагностика | Общий источник кадров учитывает доступность представлений; диагностика хранит ограниченный набор локальных измерений. | [`UiAnimationCoordinator`](src/Laveyana.Maui.UI/Animation/UiAnimationCoordinator.cs), [`UiFrameScheduler`](src/Laveyana.Maui.UI/Animation/UiFrameScheduler.cs), [`UiDiagnosticBuffer`](src/Laveyana.Maui.UI/Core/UiDiagnosticBuffer.cs) |

<details>
<summary>Основные потоки выполнения</summary>

```text
UseLaveyanaMauiUi -> UiThemeManager.Attach / Apply -> UiTheme.Create
  -> Application.Resources -> dynamic color / brush resources

UiVirtualList.SetItems -> RefreshCore -> UiVirtualListMath.Range
  -> UpdateVisible -> create / bind / release

UiFrameScheduler.Subscribe -> source factory -> Tick
  -> UiDisplayFrameClock.TryAdvance -> subscriber
  -> last subscription disposed -> source disposed
```

Менеджер ресурсов пересчитывает цвета из настроек и запрошенной системной темы. Список хранит снимок ссылок на модели и реализует только видимую область с запасом. Планировщик не рисует представления сам: он передаёт прошедшее время в секундах обработчикам приложения.

Управляемая навигация проходит через `UiNavigationService` к презентеру; отмена до публикации восстанавливает прежнее представление и историю. Задания получают кооперативные разрешения у `UiResourceCoordinator`. Подключённая по выбору очередь сохранения отправляет отделённые снимки провайдеру приложения и очищает соответствующие dirty tickets. См. контракты [навигации](docs/v1-navigation-service.md) и [сохранения](docs/v1-persistence-integration.md).

</details>

<details>
<summary>Компоненты UI и платформ</summary>

| Подсистема | Ответственность и точки входа |
| --- | --- |
| Оформление и темы | Расчёт семантических цветов и публикация ресурсов MAUI; независимая от темы типографика: [`UiTheme`](src/Laveyana.Maui.UI/Themes/UiTheme.cs), [`UiThemeManager`](src/Laveyana.Maui.UI/Themes/UiThemeManager.cs), [`UiTypography`](src/Laveyana.Maui.UI/Design/UiTypography.cs) |
| Компоновка и ввод | Компоновка стандартных представлений и адаптация размещения: [`UiAdaptiveGrid`](src/Laveyana.Maui.UI/Layout/UiAdaptiveGrid.cs), [`UiVirtualList`](src/Laveyana.Maui.UI/Layout/UiVirtualList.cs), [`UiFluentExtensions`](src/Laveyana.Maui.UI/Fluent/UiFluentExtensions.cs) |
| Настройки и обратная связь | Хранение локального состояния представлений и передача изменений приложению: [`UiSettingsPanel`](src/Laveyana.Maui.UI/Settings/UiSettingsPanel.cs), [`UiTabHost`](src/Laveyana.Maui.UI/Navigation/UiTabHost.cs), [`UiNotificationHost`](src/Laveyana.Maui.UI/Notifications/UiNotificationHost.cs) |
| Анимации и дисплей | Конечные анимации представлений и общие кадровые события: [`UiAnimator`](src/Laveyana.Maui.UI/Animation/UiMotion.cs), [`UiFrameScheduler`](src/Laveyana.Maui.UI/Animation/UiFrameScheduler.cs), [`UiVisibilityState`](src/Laveyana.Maui.UI/Display/UiVisibilityState.cs) |
| Платформенные адаптеры | Доступ к нативному окну и дисплею: [`UiWindowsChrome`](src/Laveyana.Maui.UI.Windows/Windowing/UiWindowsChrome.cs), [`UiAndroidFrameLoop`](src/Laveyana.Maui.UI.Android/Display/UiAndroidFrameLoop.cs), [`UiAndroidScreenMonitor`](src/Laveyana.Maui.UI.Android/Display/UiAndroidScreenMonitor.cs) |

</details>

## Публичный API

В быстром старте показаны регистрация и подключение темы. Раскройте нужную тему для примеров API и контрактов жизненного цикла. Сквозной пример приведён в [руководстве Showcase](docs/v1-integration.md).

<details>
<summary>Управляемая навигация окна</summary>

При наличии Workspace, диспетчера, презентера и адресов страниц приложения подключите корневую область к сервису окна. Команды приложения и нативного ввода используют одну ограниченную очередь. Не ожидайте новую команду внутри выполняющегося обработчика навигации; используйте `TryDeferNavigate` для поддерживаемого последующего перехода или `RequestStop` для остановки без ожидания.

```csharp
var input = new UiInputRouter(dispatcher);
var root = new UiNavigationScope(presenter, new()
{
    StartPage = AppPages.Player,
    HomePage = AppPages.Player,
    HistoryLimit = 50
});
var navigation = workspace.UseNavigation(root, input, new() { Capacity = 64 });
var overlays = workspace.UseOverlays();
await navigation.Root.StartAsync();
await navigation.BackAsync();
```

См. [сервис навигации](docs/v1-navigation-service.md) для fluent-конфигурации и вложенных областей.

</details>

<details>
<summary>Core</summary>

`UiKey<T>` определяет ключ по типу значения и имени с учётом регистра. `UiLifetime` даёт токен отмены для работы одного компонента или сервиса. При закрытии отправляется сигнал отмены и завершаются зарегистрированные обработчики. Завершение самих асинхронных задач ожидает их владелец.

```csharp
using Laveyana.Maui.UI.Core;

var trackCount = new UiKey<int>("track-count");
var counts = new Dictionary<UiKey<int>, int> { [trackCount] = 12 };

await using var lifetime = new UiLifetime();
using var registration = lifetime.Stopping.Register(() => Console.WriteLine("Остановка"));
await lifetime.DisposeAsync();
```

#### DI-области

Подключите DI-области явно в `MauiProgram`.

```csharp
using Laveyana.Maui.UI.Core;
using Microsoft.Extensions.DependencyInjection;

builder.Services.AddLaveyanaUiCore().AddScoped<PageState>();
```

Владелец приложения получает фабрику из контейнера хоста и держит область приложения до завершения работы. Окно можно открыть напрямую в приложении или внутри сессии.

```csharp
var factory = hostServices.GetRequiredService<UiScopeFactory>();
await using var application = factory.CreateApplication();
var session = application.CreateChild(UiScopeKind.Session);
var windowScope = session.CreateChild(UiScopeKind.Window);
var page = windowScope.CreateChild(UiScopeKind.Page);
var state = page.Services.GetRequiredService<PageState>();
```

Общие для сессии сервисы получайте через `session.Services`, сервисы страницы — через `page.Services`. У каждой области свой экземпляр DI-области .NET, а singleton-сервисы общие в пределах контейнера хоста. Задачам области передавайте `scope.Stopping`. При закрытии страницы, окна или сессии вызывайте `DisposeAsync()`. Родитель ждёт завершения дочерних областей перед освобождением своих сервисов. При выходе сначала закройте область приложения, затем контейнер хоста.

#### Диспетчеризация и время

Для обновлений из другого потока используйте диспетчер того окна MAUI, которому принадлежит интерфейс. Токен области окна позволяет отменить ожидающий вызов при закрытии окна.

```csharp
using Laveyana.Maui.UI.Dispatching;

var ui = new MauiUiDispatcher(mauiWindow.Dispatcher);
await ui.InvokeAsync(() => statusLabel.Text = "Готово", windowScope.Stopping);
```

`InvokeAsync` ждёт завершения синхронного обработчика. Отказ диспетчера и исключения обработчика получает вызывающий код. Начатый обработчик может завершиться после запроса на закрытие области.

`AddLaveyanaUiCore()` регистрирует `TimeProvider.System` по умолчанию. Сервисы могут получать `TimeProvider` через DI и использовать его для меток времени или передавать в `Task.Delay`. Тестовые часы или источник времени приложения зарегистрируйте до `AddLaveyanaUiCore()`.

#### Результаты, конфигурация и диагностика

`UiResult<T>` представляет успех, ошибку и отмену. `UiError.Code` служит стабильным кодом для программной обработки, а `UiError.Message` содержит описание для вызывающего кода.

```csharp
var maximum = UiConfiguration.Validate(proposedMaximum, value => value > 0
    ? []
    : [new UiError("maximum.invalid", "Число должно быть положительным.")]);
var result = UiResult<int>.Success(maximum);
```

В `UiConfigurationException.Errors` доступны все ошибки валидации. Проверяйте параметры до применения к активным сервисам.

Чтобы принимать события `UiDiagnosticEvent` из `UiDiagnostics.TryWrite`, зарегистрируйте `IUiDiagnosticSink` в контейнере. События получают метку времени от `TimeProvider` хоста. По умолчанию создание событий отключено. Указывайте стабильные имена подсистем и событий и передавайте данные, необходимые для диагностики.

</details>

<details>
<summary>Координатор ресурсов</summary>

Используйте координатор из области приложения для всех задач, которые делят общий бюджет. Разрешение учитывает CPU, чтение и запись до вызова `Dispose()`.

```csharp
using Laveyana.Maui.UI.Resources;

var analysis = new UiKey<UiResourceGroup>("analysis");
builder.Services.AddLaveyanaResources(new UiResourceProfile(new(6, 2, 1), reservedCpu: 1,
    groups: [new(analysis, new(3, 1, 1))]));

var resources = application.Services.GetRequiredService<UiResourceCoordinator>();
using var lease = await resources.AcquireAsync(new(analysis, 1, 2, 3, Reads: 1), application.Stopping);
int workers = lease.Granted.Cpu;
```

Запросы получают все обязательные ресурсы вместе. Приоритет растёт со временем ожидания, а при равном приоритете первым идёт старший запрос. Пока он ждёт освобождения нужных ресурсов, могут работать независимые запросы и критичные задачи в пределах резерва. `UpdateProfile` сразу меняет условия выдачи новых разрешений. Действующие разрешения сохраняются до освобождения. При заполненной очереди вызывающий код получает ошибку. `GetUsage()` показывает занятые ресурсы и длину очереди.

</details>

<details>
<summary>Система заданий</summary>

Подключите `AddLaveyanaJobs()` после регистрации координатора ресурсов. Получите `UiJobScheduler` из области приложения и создайте `UiJobGroup` для каждого владельца фоновой работы.

```csharp
using Laveyana.Maui.UI.Scheduling;

var scheduler = application.Services.GetRequiredService<UiJobScheduler>();
await using var group = scheduler.CreateGroup(analysis);
var job = group.Submit(new UiJobOptions(new(analysis, 1, 2, 3)), async context =>
{
    await context.CheckpointAsync();
    context.ReportProgress(.5);
    return context.Granted.Cpu;
});
var result = await job.WaitAsync();
```

При отправке задайте ресурсы и режим CPU, I/O или последовательного выполнения. При заполнении лимита планировщик сообщает об ошибке. Зависимости ссылаются на уже отправленные задания того же планировщика и завершаются до получения ресурсов зависимой задачей. Для вложенных заданий используйте `context.WaitForJobAsync`. В ожиданиях без использования выделенных ресурсов используйте `AwaitWithoutResourcesAsync`. При возобновлении эти операции заново получают разрешения. Пауза срабатывает на контрольной точке и освобождает ресурсы до возобновления.

Ключ single-flight объединяет совместимые операции в одной группе. Токен `WaitAsync` отменяет ожидание одного вызова. `CancelAsync()` останавливает общее задание. Повторы требуют явной политики для безопасной операции. При закрытии группа ждёт кооперативного завершения своих задач.

Правила остановки и отмены описаны в [Scheduler reliability (S02)](docs/v1-scheduler-reliability.md). Задания запрашивают остановку без ожидания, внешние владельцы дожидаются освобождения ресурсов.

[Оптимизация ресурсов (S04)](docs/v1-resource-optimization.md) описывает кооперативное перераспределение, управляемый параллелизм и изменение приоритетов.

</details>

<details>
<summary>Runtime наблюдаемого состояния</summary>

`IObservableState` даёт стандартные уведомления о свойствах, пакетные изменения и снимки зафиксированных ревизий. Изменяйте состояние в контексте владельца. Для фонового чтения используйте зафиксированный снимок. Вычисляемые свойства обновляются в порядке зависимостей. Если значение осталось прежним, ревизия сохраняется.

[Владение состоянием (S01)](docs/v1-state-ownership.md): генерируемые модели и коллекции проверяют владельца, выбранного при создании. Инициализируйте снимки в контексте владельца перед передачей фоновой работе; для общих данных используйте `UiStateOwner`.

Держите дескриптор `Subscribe`, пока нужен наблюдатель. Приостановка относится к доставке этому наблюдателю, стандартные уведомления о свойствах продолжают работать. Если буфер переполнен, при возобновлении наблюдатель получает актуальный снимок.

Генератор поставляется в NuGet-пакете `Laveyana.Maui.UI` и компилирует модели на C# 14 из .NET 10 SDK.

```csharp
using Laveyana.Maui.UI.State;

[ObservableObject]
public sealed partial class MixerState
{
    [Observable] public partial string Name { get; set; } = "Deck";
    [Observable] public partial int Level { get; set; }

    [Computed(nameof(FormatCaption), nameof(Name), nameof(Level))]
    public partial string Caption { get; }

    private string FormatCaption() => $"{Name} ({Level})";
}
```

Группируйте изменения через `((IObservableState)model).BeginUpdate()`. Значения из снимка доступны по типизированным ключам, например `MixerState.ObservableKeys.Level`. Для привязки MAUI подходит `label.SetBinding(Label.TextProperty, static (MixerState state) => state.Caption)`. Меняйте свойства в контексте модели, обычно через диспетчер окна.

Модель может наследоваться от существующего класса. Указывайте `[ObservableObject]` на каждом partial-классе, который объявляет генерируемые свойства. Иерархия использует одно ядро состояния и одну ревизию на пакет. Для унаследованного свойства берите ключ и метаданные из класса, где оно объявлено. Если корневой класс уже реализует `INotifyPropertyChanged`, добавьте `IObservablePropertyChangedPublisher`, чтобы генерируемые изменения доставлялись через его событие.

Наблюдаемые свойства поддерживают инициализаторы и ограничения доступа к setter. Методу вычисления нужен тот же тип результата с учётом nullable-аннотаций. Используйте вычисления без побочных эффектов и подготовьте зависимости до первого вызова наблюдаемого setter, вычисляемого getter или API состояния. Для обязательных исходных значений подходят инициализаторы свойств. Генератор проверяет ключи сущностей и описывает маркеры `[ObservableCollection]`, `[Entity]`, `[EntityKey]` и `[Transient]` в метаданных.

</details>

<details>
<summary>Наблюдаемые коллекции</summary>

`UiObservableCollection<T>` поддерживает вставку, удаление и перемещение диапазонов, вложенные пакеты изменений и синхронизацию по ключу. У каждой записи свой идентификатор, даже если несколько записей содержат один и тот же объект. `Synchronize(items, keySelector)` сопоставляет дубликаты в прежнем порядке их появления. Замена объекта с тем же ключом сохраняет идентификатор записи.

```csharp
using Laveyana.Maui.UI.State.Collections;

using var audible = new UiCollectionView<MixerState>(mixers, new()
{
    Filter = static mixer => mixer.Level > 0,
    Sort = Comparer<MixerState>.Create((left, right) => left.Level.CompareTo(right.Level)),
    Dependencies = new UiCollectionDependencies().On(MixerState.ObservableKeys.Level),
});
```

У каждого представления свои фильтр и стабильная сортировка. `Live` реагирует на источник и объявленные ключи. `Deferred` объединяет обновления через диспетчер владельца. `OnDemand` обновляется по вызову `Refresh()`. Освобождайте представление в контексте владельца, чтобы снять подписки.

Коллекцию или представление можно привязать к `CollectionView.ItemsSource` в MAUI. Стандартное событие передаёт изменения одного элемента или Reset. Подробные операции в пределах настроенного лимита доступны через `BatchChanged`. Визуальный адаптер может сохранить идентификатор записи через `GetEntry(index)` и восстановить её видимый индекс через `IndexOfEntry(id)`. Метод `KeyBy` возвращает идентификаторы всех видимых записей для каждого ключа, включая дубликаты.

В наблюдаемой модели объявите `[ObservableCollection] public partial UiObservableCollection<MixerState> Mixers { get; }`, чтобы генератор создал коллекцию для каждого экземпляра. У изменений коллекции собственные ревизии и событие `BatchChanged`.

</details>

<details>
<summary>Идентичность сущностей</summary>

```csharp
using Laveyana.Maui.UI.State;
using Laveyana.Maui.UI.State.Entities;

[ObservableObject, Entity]
public sealed partial class TrackState
{
    [EntityKey] public required Guid Id { get; init; }
    [Observable] public partial string Title { get; set; } = "";
}
```

Получайте общий `EntityStore<Guid, TrackState>` из области сессии. `GetAsync` присоединяется к уже запущенной загрузке того же ключа. `AcquireAsync` дополнительно возвращает аренду, которая удерживает канонический экземпляр в кэше до освобождения. Токен вызова отменяет ожидание только этого вызова. Освобождение хранилища отменяет загрузки и ждёт их выхода. Для существующих моделей можно создать хранилище через `WithKeySelector`.

При наличии загрузчика чистые сущности без аренды могут быть вытеснены по LRU и времени простоя после периода keep-alive. Пока у объекта есть внешняя сильная ссылка, он остаётся каноническим. `Prune()` применяет политику удержания и очищает собранные слабые записи. Хранилище без загрузчика удерживает все зарегистрированные сущности в пределах своей области.

`Register` по умолчанию помечает новые сущности как изменённые. При редактировании канонического экземпляра вызовите `MarkDirty`. После успешного сохранения передайте полученный идентификатор изменения в `MarkSaved`. Более позднее изменение защищено от подтверждения старого сохранения.

[Автоматическое сохранение (S03)](docs/v1-persistence-integration.md) добавляет опциональное отслеживание сохраняемых свойств и автоматическое заполнение ограниченной очереди.

[Безопасное завершение сохранения (R02)](docs/v1-persistence-shutdown.md) защищает несохранённые данные, добавляет ограниченное сохранение перед закрытием и защиту от повторного входа.

[Владение и завершение Workspace (R03)](docs/v1-workspace-shutdown.md) описывает владение представлениями и изоляцию ошибок при закрытии.

[Надёжность Overlay (R04)](docs/v1-overlay-reliability.md) описывает изоляцию ошибок закрытия, восстановление фокуса и модальной блокировки.

[Числовой ввод (R05)](docs/v1-number-input.md) описывает точные границы, нормализацию привязок и локализованное редактирование.

[Локальные обновления коллекций (R06)](docs/v1-collection-pages.md) описывает неизменяемые блоки и индекс одиночных изменений.

[Управление очередью сохранения (R07)](docs/v1-persistence-backpressure.md) описывает справедливый порядок, ограничение нагрузки и метрики очереди.

[Управление уведомлениями (R08)](docs/v1-notification-capacity.md) описывает лимиты карточек, явные группы задач, приоритеты и частоту обновлений.

[Производительность состояния и коллекций (S05)](docs/v1-state-collections-performance.md) описывает точечные обновления представлений, сокращение аллокаций и откат при ошибках вычислений.

[Секции страниц и жизненный цикл (S06)](docs/v1-workspace-lifecycle.md) описывает адаптивные секции, визуальные активности и зависимости компонентов.

[Надёжность ввода и рендеринга (S07)](docs/v1-input-rendering.md) описывает обработку Escape и изоляцию ошибок кадров.

[Стресс-тесты и проверка устройств (S08)](docs/v1-stress-device-verification.md) описывает нагрузочные сценарии и необходимые проверки на физических устройствах.

[Подготовка V1 (S09)](docs/v1-release-readiness.md) фиксирует контракты API, ограничения миграции и оставшиеся проверки. CI только собирает и проверяет пакеты; публикация требует явно опубликованного GitHub Release.

[Безопасность навигации (R01)](docs/v1-navigation-reentrancy.md) описывает неблокирующее завершение и ограниченные отложенные переходы.

[Навигационная система окна](docs/v1-navigation-service.md) объединяет ввод, операции областей, ограниченную очередь и жизненный цикл окна.

</details>

<details>
<summary>RAM-транзакции и хранение</summary>

Используйте один `UiRamContext` в контексте владельца моделей и коллекций. Значения модели стадируются по типизированным ключам, коллекции редактируются в отдельных черновиках. Перед публикацией контекст сверяет ревизии и проверяет инварианты.

```csharp
using Laveyana.Maui.UI.State.Transactions;

using var edit = context.BeginTransaction();
var result = edit.Set(track, TrackState.ObservableKeys.Title, "New title")
    .Edit(queue, draft => draft.Move(1, 0))
    .Validate(() => queue.Count > 0, "The queue must have at least one entry.")
    .Commit();
```

Обработчики могут получить согласованные снимки через `context.Capture(() => (left.CaptureSnapshot(), right.CaptureSnapshot()))`. Передавайте полученные неизменяемые снимки фоновой работе. Валидатор читает подготовленные свойства и элементы коллекций в контексте владельца. Конфликт ревизии, отказ валидации или ошибка подготовки откатывают весь пакет. `BeginUpdate()` по-прежнему группирует обычные изменения. Ошибки обработчиков после фиксации доступны в результате транзакции.

`IUiEntityPersistenceProvider<TKey, TSnapshot>` задаёт контракты загрузки, сохранения и удаления. Передавайте в `UiQueuedEntitySaver` неизменяемые снимки с ревизией и текущим идентификатором несохранённого изменения. Вызывайте `FlushAsync` по политике приложения или через Job System. Очередь объединяет записи по ключу, а `IsFlushDue` сообщает о достижении настроенного порога. Сохранёнными помечаются подтверждённые версии. При отказе, отмене или неполном подтверждении остаются записи для повторной попытки. Событие `Saved` сообщает о подтверждении и указывает, совпало ли оно с текущим изменением.

`IUiEntitySynchronizationTransport<TKey, TSnapshot>` задаёт контракт обмена с удалённым источником. Реализации хранения и транспорта предоставляют приложения.

Включайте автоматическое отслеживание через `TrackObservableChanges`; используйте одну очередь сохранения на отслеживаемое хранилище и проверяйте результат `FlushAndCloseAsync` до освобождения ресурсов. RAM-фиксация не гарантирует сохранность при аварии до подтверждения записи. См. [автоматическое сохранение](docs/v1-persistence-integration.md) и [завершение](docs/v1-persistence-shutdown.md).

</details>

<details>
<summary>Адаптивный Workspace</summary>

Зарегистрируйте раскладку в `MauiProgram`.

```csharp
using Laveyana.Maui.UI.Windowing;

builder.UseLaveyanaWorkspace(workspace => workspace
    .View(UiWorkspaceSlots.Content, context => new MixerView(context.Services))
    .View(UiWorkspaceSlots.NotificationExit, _ => new Grid())
    .View(UiWorkspaceSlots.CompactOperations, _ => new Grid())
    .FiveZoneFallback("five-zone"));
```

Подключите зарегистрированный `UiWorkspaceFactory` к окну с пустой `ContentPage` и областью приложения или сессии. У каждого окна свои представления и дочерняя область. Профили проверяются в порядке регистрации по фактической клиентской области в DIP. В условиях можно указать ориентацию, платформу и тип устройства. Для пользовательских слотов используйте `UiWorkspaceSlot<TView>`, а для вложенных элементов задайте типизированный слот сетки. Перед применением раскладки проверяются диапазоны, пересечения и циклы.

Через `SetPage` можно задать профиль, заголовок и видимость постоянных слотов. `Reserve` скрывает слот с сохранением места. `Collapse` убирает его из раскладки. При смене профиля сохраняются экземпляры представлений. Модальный слой блокирует указатель для нижних слоёв. В пятизонном профиле обычные уведомления уходят влево, а компактные операции вправо. При нехватке места внешние зоны становятся оверлеями у краёв. Нативный заголовок по-прежнему обслуживается платформенным адаптером.

</details>

<details>
<summary>Области навигации</summary>

Для Workspace предпочтителен управляемый сервис окна из примера выше. Следующий пример показывает самостоятельную область.

Задайте маршруту `UiPageKey<TParameters>` и создавайте адрес через `key.At(parameters)`. Для идентичности используйте неизменяемые параметры. У окна, панели или вкладки может быть своя `UiNavigationScope`. `UiNavigationTabs` объединяет выбор вкладки с независимыми дочерними историями.

```csharp
using Laveyana.Maui.UI.Navigation;

var track = new UiPageKey<Guid>("track");
await using var navigation = new UiNavigationScope(presenter, new()
{
    HomePage = library.At(libraryId),
    HistoryLimit = 50,
});
await navigation.NavigateAsync(track.At(trackId));
```

`History` сохраняет ветку вперёд. `Stack` удаляет пройденные назад записи. `Selection` хранит один выбор. Повторные открытия настраиваются через `AlwaysNew`, `SingleTop` и `SingleInScope`. Home по умолчанию сохраняет историю. Когда адреса Home в ней нет, он добавляется в начало. Новый переход после Back или Home очищает ветку вперёд.

Подключите область контента Workspace через `UiWorkspaceNavigationPresenter`. Его фабрика возвращает представление и настройки раскладки страницы. Подтверждение и подготовка идут вне сериализованной фиксации. Если исходную ревизию занял другой переход, запрос получает `Superseded`. Ошибка применения восстанавливает прежнее представление и историю. История хранит адреса и идентификаторы, а представлениями владеет презентер.

`OpenForResultAsync` возвращает сессию с задачей `Completion`. Временная сессия сохраняет курсор истории и возвращает к прежней записи. Типизированная сессия доступна через `UiNavigationEntry.GetResult<TResult>()`. Завершите её после выбора. Закрытие страницы или области отменяет оставшиеся результаты.

</details>

<details>
<summary>Жизненный цикл и восстановление страниц</summary>

Следующий пример использует самостоятельную область. В управляемом окне подключите её через `workspace.UseNavigation` и передайте Workspace ответственность за завершение.

Подключите `UiPageLifecyclePresenter` к пустому контейнеру контента Workspace. Используйте один экземпляр `UiPageDefinition` для семейства страниц и читайте текущий адрес из `UiPageContext.Entry`. Передайте `workspace.Context.Scope.Stopping` в `UiNavigationScope`, чтобы при закрытии окна завершались навигация и ожидание результатов страниц.

```csharp
var libraryPage = new UiPageDefinition(context => new(new LibraryView(context)))
{
    CreateViewModel = context => new LibraryViewModel(context.Scope.Services),
    Retention = new() { View = UiPageRetention.Cached },
};
var presenter = new UiPageLifecyclePresenter(workspace, outlet, dispatcher, _ => libraryPage);
await using var navigation = new UiNavigationScope(presenter, new() { Mode = UiNavigationMode.History },
    workspace.Context.Scope.Stopping);
```

Правила удержания `State`, `ViewModel` и `View` задаются независимо. `Transient` освобождает компонент при уходе со страницы, `KeepInHistory` сохраняет его до удаления записи, `Cached` использует ограниченный кэш неактивных страниц с вытеснением по давности доступа. При сигнале о нехватке памяти вызовите `TrimAsync`. `Persistent` сохраняет компонент после удаления истории в пределах заданного лимита. Кэшированный или постоянный экземпляр можно открыть по тому же адресу и определению. У временной страницы выбора компоненты освобождаются при закрытии. Компоненты, за которые отвечает DI, получайте из области страницы и указывайте для них `false` в соответствующем `Owns…`.

Подключайте визуальные подписки, таймеры и анимации через `TrackVisual`, чтобы при скрытии окна или секции они приостанавливались и возобновлялись при показе. Для панели или вкладки используйте `SetSectionVisible`, а для сигналов от экрана можно передать общую `UiVisibilityState`. `Own` освобождает аренды и группы заданий вместе с компонентом. При регистрации вне фабрики они освобождаются с областью страницы. Фоновые задания могут продолжать работу, пока визуальные обновления приостановлены.

Реализуйте `IUiPageRestorationTarget` у представления, модели представления или состояния, чтобы при возврате к записи истории восстановить прокрутку, поиск, выделение и активную категорию. В `Restore` сопоставьте сохранённые ключи с текущими данными. Для сохранения истории и снимков между запусками доступен опциональный контракт `IUiPageSessionStore`.

</details>

<details>
<summary>Навигация с мыши, клавиатуры и системных жестов</summary>

Ручная регистрация ниже относится к самостоятельному маршрутизатору. Не смешивайте её с управляемой навигацией одного окна. В управляемом Workspace передавайте сервису и адаптерам один маршрутизатор.

Создайте `UiInputRouter` на диспетчере окна. Зарегистрируйте выбранную вложенную область, область страницы и действие Home. Храните каждую регистрацию, пока активен её обработчик. Back проверяет модальную панель, оверлей, активный ввод, вложенную область, область страницы, Workspace, Home и платформу в этом порядке. Цепочка продолжается только после `NotHandled`. При переходе на Home действуют проверки выхода с открытых страниц.

```csharp
using Laveyana.Maui.UI.Input;

var input = new UiInputRouter(dispatcher);
using var pageInput = input.RegisterNavigation(UiInputLayer.PageScope, navigation);
using var homeInput = input.RegisterHome(navigation);

workspaceBuilder.View(UiWorkspaceSlots.Header, _ => new UiNavigationBar(input));
```

Размещайте `UiBackButton`, `UiForwardButton`, `UiHomeButton` и `UiNavigationBar` в слоте заголовка или в любой раскладке MAUI. Действия `Refresh` и `Cancel` доступны через тот же маршрутизатор. Своя функция сопоставления позволяет переназначить клавишу или вернуть `null` и передать ввод нативному элементу.

На Windows вызовите `UiWindowsInputAdapter.Attach(window, input)` после появления нативного содержимого WinUI. Адаптер обрабатывает XBUTTON1/2, Alt+Left/Right и Escape. При использовании `UiWindowsChrome` передайте тот же маршрутизатор в `UiChromeOptions.InputRouter`. Физический Escape тогда завершает полноэкранный режим после модальных окон и оверлеев, но до истории страниц. Явная команда Cancel сохраняет обработку в слое Workspace.

На Android создайте `UiAndroidInputAdapter` после инициализации Activity и освободите его в `OnDestroy`. Адаптер получает системный Back через AndroidX. Передавайте события `DispatchKeyEvent` и `DispatchGenericMotionEvent` в `ProcessKey` и `ProcessGenericMotion`, вызывая базовый метод при `false`. При потере фокуса в `OnWindowFocusChanged` вызовите `CancelPendingPresses`. Android управляет системным Back при открытой IME. Если событие доходит до маршрутизатора, слой Focus также умеет скрывать активную IME.

Короткое нажатие аппаратной кнопки Back с событиями down/up срабатывает при отпускании. Удержание 600 мс вызывает Home один раз. Android сообщает о начале, ходе, подтверждении и отмене предиктивного жеста через `PredictiveBackChanged`. Для получения прогресса включите Predictive Back в манифесте приложения. Через `SetSystemBackEnabled(false)` можно передать системе Back и её анимацию, например на корневой странице без активных обработчиков.

</details>

<details>
<summary>Оформление и настройки</summary>

Используйте `UiThemeSettings` для выбора палитры и режима оформления. [`UiAppearanceEditor`](src/Laveyana.Maui.UI/Controls/UiAppearanceEditor.cs) сообщает об изменениях; приложение решает, когда применить и сохранить их. [`UiThemePreferences`](src/Laveyana.Maui.UI/Settings/UiThemePreferences.cs) — необязательный адаптер MAUI Preferences, а не автоматический сервис хранения.

```csharp
using Laveyana.Maui.UI.Controls;
using Laveyana.Maui.UI.Settings;

// themes is the application's UiThemeManager.
var editor = Ui.Appearance(themes.Settings);
editor.SettingsChanged += (_, next) =>
{
    themes.Apply(next);
    UiThemePreferences.Save(next, "example.ui");
};

var settings = Ui.Settings()
    .Section("Appearance", () => editor)
    .Section("About", () => Ui.Text("Document browser"));
```

Для восстановления сохранённых настроек передайте `UiThemePreferences.Load("example.ui")` в `themes.Attach`. Используйте отдельный префикс для независимых наборов настроек. Разделы настроек и вкладки создают содержимое по запросу и сохраняют созданное представление.

#### Типографика, ввод и привязки

`UiTypography` определяет роли заголовков страниц/разделов, названий объектов, основного и второстепенного текста, подписей, действий и чисел. Он применяет параметры шрифта, переносы и системное масштабирование; высота и максимальное количество строк задаются для надписей. Переопределяйте роли через поставщик стилей. [`UiDesignTokens`](src/Laveyana.Maui.UI/Design/UiDesignTokens.cs) задаёт значения фабрик независимо от типографики.

```csharp
using Laveyana.Maui.UI.Design;

// Use an alias registered by the host application's font configuration.
var typography = new UiTypography("AppFont", role =>
    role == UiTextRole.ItemTitle
        ? UiTypography.Default(role) with { FontSize = 15 }
        : UiTypography.Default(role));
typography.Apply(new Label { Text = "Document title" }, UiTextRole.ItemTitle);
```

[`UiNumberInput`](src/Laveyana.Maui.UI/Controls/UiNumberInput.cs) предоставляет привязываемое свойство `Value`, нормализацию диапазона и сброс. [`UiColorPicker`](src/Laveyana.Maui.UI/Controls/UiColorPicker.cs) предоставляет выбор цвета и необязательный адаптер указателя. [`UiBindingExtensions`](src/Laveyana.Maui.UI/Fluent/UiBindingExtensions.cs) формирует стандартные привязки MAUI из выражений; это не отдельная система состояния или наблюдения.

</details>

<details>
<summary>Виртуализированные списки</summary>

`UiVirtualList<TItem, TRow>` реализует строки фиксированной высоты и переиспользует их представления при изменении видимой области. Передайте отдельные ненулевые экземпляры моделей, фабрику строки и обработчик привязки.

```csharp
using Laveyana.Maui.UI.Layout;

var list = new UiVirtualList<DocumentRow, Label>(
    rowHeight: 44,
    create: () => new Label { VerticalTextAlignment = TextAlignment.Center },
    bind: (label, item, _) => label.Text = item.Title);
list.SetItems([new("First document"), new("Second document")]);

// Application model, declared at type scope:
sealed record DocumentRow(string Title);
```

Используйте `SetItems` для замены снимка моделей и `Refresh` после изменения свойств существующих моделей. Передайте необязательный обработчик `release`, чтобы снимать подписки прежней модели перед повторным использованием строки. Обработчик привязки также должен допускать повторный вызов для той же модели.

Задайте `ScrollAnchorKey`, чтобы сохранить верхнюю видимую строку и её смещение при вставке и перестановке элементов. `UiSwipeActions.Wrap` добавляет к строке действия с обеих сторон через MAUI SwipeView. Те же действия можно передать в `ShowMenu` для управления клавиатурой и мышью.

#### Контракт виртуализации

Прокрутка и изменение размера, оставляющие те же строки видимыми, не повторяют привязку. Явное обновление и замена моделей выполняют её. Повторные запросы обновления внутри обработчика объединяются, ожидающая замена моделей применяется в следующем проходе. Строки за пределами видимой области освобождаются и помещаются в пул; при уменьшении области размер свободного пула ограничивается. Выгрузка освобождает активные привязки и очищает пул. `RealizedCount` показывает число прикреплённых строк. Для содержимого переменной высоты используйте MAUI `CollectionView`.

</details>

<details>
<summary>Поиск и сортировка списков</summary>

Регистрируйте поля поиска и типизированные критерии сортировки через `UiListQueryBuilder<T>`. Пересоздавайте снимок при изменении исходных данных. При очередном вводе переиспользуйте снимок и отменяйте устаревшие запросы через токен. Приложение отвечает за хранение настроек и локализацию меню.

```csharp
var search = new UiListQueryBuilder<DocumentRow>()
    .SearchBy("title", row => row.Title)
    .SortBy("title", row => row.Title, StringComparer.CurrentCultureIgnoreCase)
    .Build(documents);

var rows = await search.ApplyAsync(
    new() { Text = userQuery, SortBy = "title" },
    TimeSpan.FromMilliseconds(125), cancellationToken);
```

`UiListActionBar` располагает переданные приложением кнопки сортировки и настроек поиска, поле запроса и необязательную кнопку редактирования в одной строке. Результат можно назначать виртуализированному списку или `CollectionView`.

</details>

<details>
<summary>Оверлеи рабочей области</summary>

Передайте `UiInputRouter` окна в `workspace.UseOverlays(input)`. Метод `ShowMenu` открывает контекстное меню, а `Show` принимает произвольное содержимое всплывающей или модальной панели. Панель следует за опорным элементом при прокрутке и изменении размеров окна. Back и Escape закрывают верхний доступный оверлей и возвращают фокус. Для диалога с явными кнопками закрытия задайте `DismissOnBack = false`.

```csharp
using Laveyana.Maui.UI.Overlays;

var overlays = workspace.UseOverlays(input);
detailsButton.Clicked += (_, _) => overlays.ShowMenu(detailsButton,
    [new UiOverlayAction("Переименовать", OpenRenameDialog)]);

var dialog = overlays.Show(dialogContent, new() { IsModal = true, InitialFocus = firstField });
// Кнопка в диалоге может вызвать dialog.Close().
```

Для собственного хоста разместите `UiOverlayBackdrop` под стеком. Передавайте изменения видимости в `SetOpen`, а время кадра в `Advance`. Вызовите `Finish` при приостановке кадрового цикла.

</details>

<details>
<summary>Уведомления и визуальные обновления</summary>

`workspace.UseNotifications()` включает раздельное размещение. Обычные уведомления уходят влево и удаляются. Фоновые задания сворачиваются вправо, разворачиваются по завершении и снова уходят вправо с результатом. В узком окне компактные карточки остаются справа и располагаются у противоположного края по вертикали. В самостоятельном хосте этот режим включает `UiNotificationStyle.SplitNotificationFlow`.

Вызовите `ObserveJobs().TryTrack(handle, title)` на UI-потоке, чтобы показать карточку существующего задания. Адаптер считывает прогресс раз в 150 мс по умолчанию и добавляет действия паузы, продолжения и отмены. Повторная регистрация использует ту же карточку. Если все восемь мест заняты, `TryTrack` возвращает false. Лимит, интервал и подписи задаются через `UiJobNotificationOptions`.

Чтобы использовать общий кадровый цикл, передайте обработчик изменения потребности в кадрах. Пока `NeedsDisplayFrames` равно true, вызывайте `AdvanceDisplayFrame` с монотонным временем в секундах. При уходе окна в фон вызовите `PauseDisplayFrames`. Приложение также может напрямую обновить или завершить карточку.

```csharp
using Laveyana.Maui.UI.Notifications;

// Keep this host for the lifetime of the owning Grid.
var notifications = new UiNotificationHost(root);
var job = notifications.ShowNotification("Import", "Reading documents", running: true);
job.Update("Processing documents", progress: 0.45);
job.Complete("Import", "Completed", retain: true);
```

Используйте `TryShowNotification`, если возможен отказ из-за лимита, `TryAppendNotification` для накопления связанных сообщений в одной ограниченной карточке и `TryTrackGroup` для фиксированной группы заданий. `ShowNotification` выбрасывает исключение при отказе в размещении. См. [политику уведомлений](docs/v1-notification-capacity.md).

</details>

<details>
<summary>Анимации рабочей области</summary>

Настройте `workspace.UseAnimations()` перед созданием хоста уведомлений, чтобы уведомления, оверлеи, переходы и отображаемые компоненты использовали общий источник кадров. Для отдельных компонентов задайте лимит FPS через `TrackFrames`. Когда задан и лимит окна, действует меньший из двух. Источник останавливается, когда окно скрыто или последний подписчик приостановлен.

```csharp
using Laveyana.Maui.UI.Animation;
using Laveyana.Maui.UI.Windows.Display;

var animation = workspace.UseAnimations(UiWindowsFrameLoop.Start,
    new() { FrameRate = UiFrameRate.Fps120 });
animation.SetReducedMotion(!UiWindowsFrameLoop.SystemAnimationsEnabled);
page.TrackVisual(animation.TrackFrames(DrawSpectrum, framesPerSecond: 60, visible: false));
```

Для кадровых событий платформы доступны `UiWindowsFrameLoop.Start` и `UiAndroidFrameLoop.Start`. По умолчанию используется таймер диспетчера окна. Вызывайте `SetReducedMotion` при изменении настройки. Декоративные анимации сразу переходят в конечное состояние, а компоненты могут продолжить обновляться, пока видимы. Новый вызов `AnimateAsync` для того же элемента и канала заменяет текущую анимацию.

`UiAnimator` подходит для самостоятельных анимаций прозрачности и перемещения. Ограничения FPS задают частоту кадровых вызовов. Фактическая частота зависит от дисплея и нагрузки.

#### Общий кадровый источник Android

```csharp
using Laveyana.Maui.UI.Animation;
using Laveyana.Maui.UI.Android.Display;

// Android: create, subscribe and dispose on the UI thread.
var scheduler = new UiFrameScheduler(tick =>
    UiAndroidFrameLoop.Start(tick)
        ?? throw new InvalidOperationException("No display source."));
var subscription = scheduler.Subscribe(elapsed =>
    graphicsView.Invalidate(), framesPerSecond: 60);

// On view/window teardown:
subscription.Dispose();
scheduler.Dispose();
```

В примере предполагаются существующий `GraphicsView` и UI-поток Android. В реальном представлении храните планировщик и подписку до прекращения активности содержимого. `framesPerSecond: 0` принимает все доступные события источника. Количество вызовов не является измерением кадров, представленных GPU.

</details>

<details>
<summary>Платформенная интеграция</summary>

Windows предоставляет настраиваемый заголовок, нативные области перетаскивания, вкладки, кнопки окна и полноэкранный режим. Android предоставляет [`UiAndroidWindow`](src/Laveyana.Maui.UI.Android/Windowing/UiAndroidWindow.cs) для системных панелей и показа поверх блокировки, а также кадровые события и монитор экрана. Используйте эти API только на соответствующей платформе.

#### Заголовок окна Windows

```csharp
#if WINDOWS
using Laveyana.Maui.UI.Windows.Windowing;
using Microsoft.Maui.LifecycleEvents;

// In MauiProgram, before builder.Build():
builder.ConfigureLifecycleEvents(events => events.AddWindows(windows =>
    windows.OnPlatformWindowSubclassed((native, _) => UiWindowsChrome.Prepare(native))));

// After the MAUI Window has its native handler:
var chrome = UiWindowsChrome.Attach(window, new UiChromeOptions
{
    Title = "Document browser",
    Height = 44
});
#endif
```

Храните возвращённый экземпляр `UiWindowsChrome` вместе с окном. `Attach` может вернуть null, если недоступна настройка заголовка, обработчик или требуемый presenter. В таком случае используйте обычный заголовок приложения. Применяйте тему через `ApplyTheme`, синхронизируйте навигацию через `SetActiveTab`, учитывайте `ContentInset` в компоновке и освобождайте собственные подписки при закрытии. F11 переключает полноэкранный режим; Escape завершает его.

</details>

## Жизненный цикл и ограничения

- UI-представления, темы и визуальные подписки принадлежат своему UI-контексту; генерируемое состояние и коллекции контролируют контекст создания. Для фоновой работы используйте зафиксированные снимки.
- Область владеет дочерними областями и сервисами. Отмените принадлежащие ей задания и дождитесь их извне обработчиков. Обработчики, от которых зависит завершение, должны использовать `RequestStop` вместо ожидания собственного освобождения.
- Используйте управляемую навигацию для единого потока команд окна. У страниц и сохранённых компонентов явное владение; скрытая визуальная активность приостанавливается.
- RAM-транзакции не являются долговременным хранилищем. Приложение реализует сохранение и транспорт; автоматические вычисляемые зависимости от состава коллекций и вложенного состояния не реализованы. См. [готовность релиза](docs/v1-release-readiness.md).
- Лимиты FPS ограничивают вызовы обновления, а не отображённые кадры. Нативное поведение Windows/Android требует проверки на устройствах; Apple-платформы используют переносимые компоненты без отдельных нативных адаптеров.

<details>
<summary>Владение UI, локализация и ограничения отрисовки</summary>

- Объекты UI, ресурсы темы, кадровые подписки и платформенные обработчики принадлежат своему UI-потоку. Библиотека не предоставляет универсальную синхронизацию потоков.
- Освобождайте менеджер темы при завершении его владельца, контейнер уведомлений вместе с его представлением и кадровые планировщики/подписки, когда визуальные обновления больше не нужны. Последняя подписка освобождает источник; обработчик может удалить себя.
- Ограничение частоты кадров управляет запрашиваемыми обновлениями, а не реальной частотой дисплея или представленными FPS. `UiVisibilityState` представляет доступность отрисовки; приложение передаёт изменения жизненного цикла. На Android `UiAndroidScreenMonitor` связывает события Activity и экрана.
- Ядро платформонезависимо; адаптеры Windows и Android недоступны на платформах Apple. Компиляционные проверки не заменяют тестирование компоновки, ввода, доступности и нативного окна на устройстве.
- Некоторые встроенные подписи и описания доступности сейчас на русском языке; не все компоненты поддерживают переопределение локализации. Списки фиксированной высоты требуют подходящего размера строк при увеличенном системном масштабе текста.

</details>

<details>
<summary>Жизненный цикл Android и состояние экрана</summary>

Храните один монитор экрана на Activity: `Start` в OnStart, `SetResumed(true/false)` в OnResume/OnPause, `Stop` в OnStop и `Dispose` в OnDestroy. Подпишитесь на `State.RenderAvailabilityChanged` для реакции на доступность. [`UiScreen`](src/Laveyana.Maui.UI/Display/UiScreen.cs) управляет запретом автоматического выключения экрана; он не разблокирует устройство. Показ поверх блокировки не обходит аутентификацию или ограничения фонового запуска. Приложение отвечает за чувствительное содержимое и восстановление параметров экрана.

</details>

## Репозиторий и точки расширения

```text
src/
  Laveyana.Maui.UI/
  Laveyana.Maui.UI.Generators/
  Laveyana.Maui.UI.Windows/
  Laveyana.Maui.UI.Android/
examples/Laveyana.Maui.UI.Showcase/
tests/
  Laveyana.Maui.UI.Core.Tests/
  Laveyana.Maui.UI.Generators.Tests/
  Laveyana.Maui.UI.ObservablePackage.Smoke/
  Laveyana.Maui.UI.Tests/
  Laveyana.Maui.UI.Smoke/
docs/
tools/
.github/workflows/
```

В `src/` находятся публичные библиотеки; в `examples/` — самостоятельное Android-приложение демонстрации; в `tests/` — платформонезависимые тесты и платформенные потребители для компиляционных проверок. Документация и скрипты проверки расположены в `docs/`, `tools/` и `.github/workflows/`.


<details>
<summary>Точки изменения реализации и регрессионные тесты</summary>

| Задача | Точки изменения | Связанные тесты |
| --- | --- | --- |
| Тема или палитра | [`UiTheme`](src/Laveyana.Maui.UI/Themes/UiTheme.cs), [`UiThemeManager`](src/Laveyana.Maui.UI/Themes/UiThemeManager.cs) | [`ThemeAndNumberTests`](tests/Laveyana.Maui.UI.Tests/ThemeAndNumberTests.cs), [`VisibilityAndPaletteTests`](tests/Laveyana.Maui.UI.Tests/VisibilityAndPaletteTests.cs) |
| Типографика или значения фабрик | [`UiTypography`](src/Laveyana.Maui.UI/Design/UiTypography.cs), [`UiDesignTokens`](src/Laveyana.Maui.UI/Design/UiDesignTokens.cs) | [`TypographyTests`](tests/Laveyana.Maui.UI.Tests/TypographyTests.cs) |
| Переиспользование строк или геометрия | [`UiVirtualList`](src/Laveyana.Maui.UI/Layout/UiVirtualList.cs), [`UiVirtualListMath`](src/Laveyana.Maui.UI/Layout/UiVirtualListMath.cs) | [`VirtualListTests`](tests/Laveyana.Maui.UI.Tests/VirtualListTests.cs), [`GeometryTests`](tests/Laveyana.Maui.UI.Tests/GeometryTests.cs) |
| Доставка событий и ограничение частоты | [`UiFrameScheduler`](src/Laveyana.Maui.UI/Animation/UiFrameScheduler.cs), [`UiDisplayFrameClock`](src/Laveyana.Maui.UI/Animation/UiDisplayFrameClock.cs) | [`FrameSchedulerTests`](tests/Laveyana.Maui.UI.Tests/FrameSchedulerTests.cs), [`SharedDisplayTests`](tests/Laveyana.Maui.UI.Tests/SharedDisplayTests.cs) |
| Заголовок или состояние экрана платформы | [`UiWindowsChrome`](src/Laveyana.Maui.UI.Windows/Windowing/UiWindowsChrome.cs), [`UiAndroidScreenMonitor`](src/Laveyana.Maui.UI.Android/Display/UiAndroidScreenMonitor.cs) | [Smoke](tests/Laveyana.Maui.UI.Smoke) |
| Core и задания | [`UiScope`](src/Laveyana.Maui.UI/Core/UiScope.cs), [`UiJobScheduler`](src/Laveyana.Maui.UI/Scheduling/UiJobScheduler.cs), [`UiResourceCoordinator`](src/Laveyana.Maui.UI/Resources/UiResourceCoordinator.cs) | [`UiScopeTests`](tests/Laveyana.Maui.UI.Core.Tests/UiScopeTests.cs) |
| Состояние и коллекции | [`UiStateOwner`](src/Laveyana.Maui.UI/State/UiStateOwner.cs), [`UiObservableCollection`](src/Laveyana.Maui.UI/State/Collections/UiObservableCollection.cs), [`UiCollectionView`](src/Laveyana.Maui.UI/State/Collections/UiCollectionView.cs) | [`ObservableCollectionViewTests`](tests/Laveyana.Maui.UI.Core.Tests/ObservableCollectionViewTests.cs) |
| Сущности и хранение | [`UiRamContext`](src/Laveyana.Maui.UI/State/Transactions/UiRamContext.cs), [`EntityStore`](src/Laveyana.Maui.UI/State/Entities/EntityStore.cs), [`UiQueuedEntitySaver`](src/Laveyana.Maui.UI/State/Persistence/UiQueuedEntitySaver.cs) | [`QueuedEntitySaverTests`](tests/Laveyana.Maui.UI.Core.Tests/QueuedEntitySaverTests.cs) |
| Рабочая область и страницы | [`UiWorkspaceBuilder`](src/Laveyana.Maui.UI/Windowing/UiWorkspaceBuilder.cs), [`UiWorkspaceWindow`](src/Laveyana.Maui.UI/Windowing/UiWorkspaceWindow.cs), [`UiPageLifecyclePresenter`](src/Laveyana.Maui.UI/Navigation/Lifecycle/UiPageLifecyclePresenter.cs) | [`WorkspaceIntegrationTests`](tests/Laveyana.Maui.UI.Tests/WorkspaceIntegrationTests.cs) |
| Навигация и ввод | [`UiNavigationService`](src/Laveyana.Maui.UI/Navigation/Runtime/UiNavigationService.cs), [`UiNavigationScope`](src/Laveyana.Maui.UI/Navigation/Runtime/UiNavigationScope.cs), [`UiInputRouter`](src/Laveyana.Maui.UI/Input/UiInputRouter.cs) | [`NavigationServiceTests`](tests/Laveyana.Maui.UI.Core.Tests/NavigationServiceTests.cs) |
| Оверлеи и уведомления | [`UiOverlayHost`](src/Laveyana.Maui.UI/Overlays/UiOverlayHost.cs), [`UiNotificationHost`](src/Laveyana.Maui.UI/Notifications/UiNotificationHost.cs), [`UiJobNotificationAdapter`](src/Laveyana.Maui.UI/Notifications/UiJobNotificationAdapter.cs) | [`JobNotificationTests`](tests/Laveyana.Maui.UI.Tests/JobNotificationTests.cs) |
| Оформление и контролы | [`UiThemeManager`](src/Laveyana.Maui.UI/Themes/UiThemeManager.cs), [`Ui`](src/Laveyana.Maui.UI/Controls/Ui.cs), [`UiVirtualList`](src/Laveyana.Maui.UI/Layout/UiVirtualList.cs) | [`ThemeAndNumberTests`](tests/Laveyana.Maui.UI.Tests/ThemeAndNumberTests.cs) |
| Отрисовка и диагностика | [`UiAnimationCoordinator`](src/Laveyana.Maui.UI/Animation/UiAnimationCoordinator.cs), [`UiFrameScheduler`](src/Laveyana.Maui.UI/Animation/UiFrameScheduler.cs), [`UiDiagnosticBuffer`](src/Laveyana.Maui.UI/Core/UiDiagnosticBuffer.cs) | [`AnimationCoordinatorTests`](tests/Laveyana.Maui.UI.Tests/AnimationCoordinatorTests.cs) |
| Генерация исходного кода | [`ObservableGenerator`](src/Laveyana.Maui.UI.Generators/ObservableGenerator.cs) | [`ObservableGeneratorTests`](tests/Laveyana.Maui.UI.Generators.Tests/ObservableGeneratorTests.cs) |

</details>

## Тестирование и участие в разработке

Репозиторий использует .NET SDK, указанный в [global.json](global.json). Запустите платформонезависимые тесты NUnit на Linux или Windows без установки платформенных workloads:

```bash
dotnet test tests/Laveyana.Maui.UI.Core.Tests/Laveyana.Maui.UI.Core.Tests.csproj -c Release
dotnet test tests/Laveyana.Maui.UI.Tests/Laveyana.Maui.UI.Tests.csproj -c Release
dotnet test tests/Laveyana.Maui.UI.Generators.Tests/Laveyana.Maui.UI.Generators.Tests.csproj -c Release
```

| Проект | Назначение |
| --- | --- |
| [Laveyana.Maui.UI.Core.Tests](tests/Laveyana.Maui.UI.Core.Tests) | Переносимое ядро, области, задания, состояние, транзакции, сохранение и навигация; MAUI workloads не требуются. |
| [Laveyana.Maui.UI.Generators.Tests](tests/Laveyana.Maui.UI.Generators.Tests) | Компиляция и диагностика Roslyn, наследование между сборками и переиспользование результатов генерации. |
| [Laveyana.Maui.UI.ObservablePackage.Smoke](tests/Laveyana.Maui.UI.ObservablePackage.Smoke) | Отдельный потребитель NuGet. Команда `bash tools/verify_observable_package.sh` на Linux x64 с инструментами .NET 10 NativeAOT запускает обычную, trimmed и нативную сборки. |
| [Laveyana.Maui.UI.Tests](tests/Laveyana.Maui.UI.Tests) | Контролы, темы, Workspace, сохранение страниц, оверлеи, уведомления, ввод и доставка кадров. |
| [Laveyana.Maui.UI.Smoke](tests/Laveyana.Maui.UI.Smoke) | Компиляция потребителя MAUI с ядром и соответствующим платформенным адаптером; требует соответствующий workload. |
| [Laveyana.Maui.UI.Showcase](examples/Laveyana.Maui.UI.Showcase) | Пример Android со 100–50 000 строками, уведомлениями, цветовым пикером и двумя независимо ограниченными кадровыми подписками. |

Workflow [Verify](.github/workflows/verify.yml) запускает тесты, проверяет версионирование и правила workflows, собирает потребителей Windows и Android и упаковывает кандидаты. [Extended Regression](.github/workflows/extended-regression.yml) повторяет тесты и добавляет компиляционные проверки Apple по расписанию или при ручном запуске.

<details>
<summary>Пример Android и компиляционные проверки</summary>

```bash
# Android workload required
dotnet build tests/Laveyana.Maui.UI.Smoke/Laveyana.Maui.UI.Smoke.csproj -c Release -p:SmokeTargetFramework=net10.0-android
dotnet build examples/Laveyana.Maui.UI.Showcase/Laveyana.Maui.UI.Showcase.csproj -c Release
```

Для Windows используйте `SmokeTargetFramework=net10.0-windows10.0.19041.0` на Windows с поддержкой MAUI. Для Apple используйте `net10.0-ios` или `net10.0-maccatalyst` на macOS с соответствующими workloads и Xcode. Проверяйте взаимодействие и отрисовку в демонстрационном приложении на устройстве; счётчики обновлений не измеряют отображённые FPS.

</details>

Приветствуются Issues и Pull Requests. В отчёте об ошибке указывайте платформу, версии SDK и пакетов, минимальный пример воспроизведения, ожидаемое и фактическое поведение. Размещайте платформенный код в соответствующем адаптере, добавляйте регрессионные тесты изменённого поведения и документируйте изменения публичного API в обеих языковых версиях. Версии релизов согласуются в `Directory.Build.props` и публикуются через проверяемый workflow релиза; обычный вклад не требует повышения версии.

## Документация и лицензия

Лицензия проекта: [MIT](LICENSE). Раскройте указатель для подробных руководств.

<details>
<summary>Указатель документации</summary>

- [Базовый срез V1](docs/v1-baseline.ru.md)
- [Кадровый цикл и списки](docs/frame-scheduler-and-lists.md)
- [Общие графические компоненты](docs/shared-display-controls.md)
- [Платформенная поддержка](docs/platforms.ru.md)
- [Интеграция Windows](docs/windowing.ru.md)
- [Версионирование](docs/versioning.ru.md)
- [Публикация](docs/publishing.ru.md)
- [Миграция](docs/migration.ru.md)
- [Интеграция Workspace](docs/v1-integration.md)
- [Сервис навигации окна](docs/v1-navigation-service.md)
- [Владение состоянием](docs/v1-state-ownership.md)
- [Автоматическое сохранение](docs/v1-persistence-integration.md)
- [Завершение сохранения](docs/v1-persistence-shutdown.md)
- [Секции страниц Workspace](docs/v1-workspace-lifecycle.md)
- [Надёжность оверлеев](docs/v1-overlay-reliability.md)
- [Лимиты и группировка уведомлений](docs/v1-notification-capacity.md)
- [Проверка на устройствах](docs/v1-stress-device-verification.md)
- [Готовность релиза](docs/v1-release-readiness.md)
- [Аудит V1](docs/v1-audit.ru.md)

</details>

<details>
<summary>Зависимости и уведомления при распространении</summary>

Laveyana.Maui.UI распространяется по [лицензии MIT](LICENSE), copyright © 2026 ivmu5. Основная внешняя зависимость — [Microsoft.Maui.Controls](https://www.nuget.org/packages/Microsoft.Maui.Controls/10.0.120) ([лицензия .NET MAUI](https://github.com/dotnet/maui/blob/main/LICENSE.TXT), MIT). Адаптер Windows использует WinUI / Windows App SDK через платформенный workload; [лицензия исходников Windows App SDK](https://github.com/microsoft/WindowsAppSDK/blob/main/LICENSE) — MIT, а на распространяемые компоненты SDK действуют собственные применимые условия. Адаптер Android использует AndroidX Core через workload; привязки [Xamarin.AndroidX.Core](https://www.nuget.org/packages/Xamarin.AndroidX.Core/) имеют лицензию MIT, а исходная библиотека AndroidX — Apache-2.0. При распространении сторонних компонентов сохраняйте применимые уведомления об авторских правах, лицензии и NOTICE. Зависимости только для тестирования не являются прямыми зависимостями публикуемых пакетов библиотеки.

[Microsoft.Extensions.DependencyInjection.Abstractions 10.0.0](https://www.nuget.org/packages/Microsoft.Extensions.DependencyInjection.Abstractions/10.0.0) (MIT) предоставляет контракты DI. [Microsoft.CodeAnalysis.CSharp 5.0.0](https://www.nuget.org/packages/Microsoft.CodeAnalysis.CSharp/5.0.0) (MIT) — закрытая зависимость сборки поставляемого генератора; сам Roslyn предоставляет хост компилятора.

</details>
