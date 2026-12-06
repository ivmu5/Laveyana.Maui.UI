# Laveyana.Maui.UI V1. Этап 00

[English](../../en/history/v1-baseline.md) | Русский · [Документация](../README.md)

Срез от 5 декабря 2026 года. Локальные проверки выполнены в Release на Linux x64 с .NET SDK 10.0.402 и runtime 10.0.13. На момент среза открытых PR в трёх репозиториях не было.

## Исходные версии

| Репозиторий | `master` | SDK и пакеты | CI на момент среза |
| --- | --- | --- | --- |
| Laveyana.Maui.UI | [`8c3f48209b3672eec6fd692516f4be5ef38349e7`](https://github.com/ivmu5/Laveyana.Maui.UI/commit/8c3f48209b3672eec6fd692516f4be5ef38349e7) | `global.json` 10.0.400 с `latestFeature`, MAUI Controls 10.0.120, все три пакета UI 0.26.12.3 | `Verify` на этом SHA прошёл NUnit на Windows и Ubuntu, сборку потребителей и упаковку Windows/Android. Автоматический релиз прошёл. [Verify](https://github.com/ivmu5/Laveyana.Maui.UI/actions/runs/47489250799) · [Релиз](https://github.com/ivmu5/Laveyana.Maui.UI/releases/tag/v0.26.12.3) |
| LavPulse | [`92ecbee93597b00e4391336f900c9e6ff5416029`](https://github.com/ivmu5/LavPulse/commit/92ecbee93597b00e4391336f900c9e6ff5416029) | CI использует SDK 10.0.x для Windows/Android и 10.0.203 для Apple. MAUI Controls 10.0.120, пакеты UI по умолчанию 0.26.12.2 | Для этого merge commit запусков не найдено. На head PR #243 прошли сборки Windows, Android, Apple и интеграция исходников пятизонного Workspace. [Сборки](https://github.com/ivmu5/LavPulse/actions/runs/47486613650) · [Интеграция](https://github.com/ivmu5/LavPulse/actions/runs/47486613654) |
| LavOSC | [`95c438097f320c6d7b0e326055b9b52d846e99d4`](https://github.com/ivmu5/LavOSC/commit/95c438097f320c6d7b0e326055b9b52d846e99d4) | CI использует SDK 10.0.x. MAUI Controls 10.0.120, модули 0.1.0, собственной ссылки на пакеты UI нет | Windows workflow запускается вручную. Запусков на `master` не найдено. [Workflow](https://github.com/ivmu5/LavOSC/blob/95c438097f320c6d7b0e326055b9b52d846e99d4/.github/workflows/windows.yml) |

Пятизонный Workspace уже есть в `UiWorkspaceLayout` и в коде LavPulse. Обычная сборка LavPulse выбирает геометрию предыдущей версии из-за версии в `SharedUi.props`. В CI вариант с пятью зонами включается через `EnableFiveZoneWorkspace` и `LaveyanaMauiUiSource` на зафиксированном SHA исходников UI. Переключение версии пакета следует проверять как самостоятельное изменение потребителя. [SharedUi.props](https://github.com/ivmu5/LavPulse/blob/92ecbee93597b00e4391336f900c9e6ff5416029/SharedUi.props) · [Five-zone CI](https://github.com/ivmu5/LavPulse/blob/92ecbee93597b00e4391336f900c9e6ff5416029/.github/workflows/five-zone-source.yml)

## Текущие контракты и порядок изменений

| Этапы | Ответственный модуль | Что переиспользуем и что проверяем при переходе |
| --- | --- | --- |
| 01 | Core | `UseLaveyanaMauiUi` регистрирует тему. Добавляем независимые контракты в `Laveyana.Maui.UI.Core` в существующей сборке. Области приложения, сессии, окна и страницы подключаются явно. Проверяем изоляцию и завершение сервисов без MAUI. |
| 02–03 | Resources и Scheduling | LavPulse использует `TrackAnalysisSlots`, `TrackOperationGates`, очереди подготовки и отдельные лимиты метаданных и обложек. Адаптируем фоновые операции по одной, сравнивая задержки, отмену и результаты. Рендер аудио остаётся у `Laveyana.Audio.Playback`. |
| 04–08 | State, Collections, Entities, Transactions и Storage | LavPulse держит каталог и метаданные в `LocalTrackStore`, а идентичность записей очереди — в `PlaybackQueue`. Подключаем реактивность поверх текущего хранения. Проверяем дубли треков, согласованность изменений и ошибки сохранения. Универсальные провайдеры отложены. |
| 09 | Workspace и адаптеры окон | Сохраняем `UiWorkspaceLayout`, `UiAdaptiveGrid`, `UiRailLayout`, `UiWindowsChrome`, `UiAndroidWindow`, заголовок и оконные команды LavOSC. Расширяем геометрию и добавляем применение раскладки к существующим View. Проверяем обе схемы боковых зон, resize и поворот. |
| 10–12 | Navigation, Lifecycle и Platform Input | Сохраняем контракт `UiTabHost`, `UiVisibilityState`, приоритет `WorkspaceBackNavigation` в LavPulse и переключение секций из заголовка LavOSC. Добавляем историю и области параллельно существующим маршрутам. Проверяем подтверждение при выходе из редактора, сохранение прокрутки, фокус и сочетания ввода. |
| 13 | Overlays и Notifications | Переиспользуем `UiOverlayBackdrop`, `UiNotificationHost` и `UiNotificationFlowPolicy`. Фоновые задания подключаем через адаптер, используя существующее поведение завершения и правую компактную зону. Проверяем закрытие вложенных оверлеев, действие Back и повторное завершение. |
| 14–15 | Animation, Controls и Themes | Сохраняем `UiFrameScheduler`, `UiDisplayFrameClock`, `UiVirtualList`, `UiListQuery`, `UiThemeManager`, дизайн-токены и системное состояние экрана. Проверяем лимиты кадров, видимость, сброс переиспользованных строк и текущие настройки тем. DSP и спектр LavPulse сохраняют собственный быстрый путь. |
| 16–19 | Интеграция, диагностика и выпуск | Текущие образцы — Android Showcase для списков, уведомлений, палитры и кадровых подписок, Smoke для компиляции потребителей. Расширяем образцы по мере готовности модулей. Диагностику подключаем к локальному журналу LavPulse, а миграции ведём отдельно для каждого приложения. Порядок ручного выпуска V1 относится к этапу 19. |

Совместимость проверяется по существующим публичным типам, сборкам Smoke и готовым потребителям. Новый код Core поставляется в основном пакете, а его исходники компилируются независимым тестовым проектом. Ветки зависимых подсистем открываем после стабилизации нужных контрактов. Workspace и Navigation могут развиваться параллельно с Resources и State после готовности Core.

## Локальный baseline

| Проверка | Результат |
| --- | --- |
| Laveyana.Maui.UI | 45 из 45 NUnit, TRX валиден, 9 тестов правил версии и CI прошли, переносимый NuGet собран. |
| LavPulse с пакетом | `Laveyana.Audio.Playback.Checks` прошёл с 0.26.12.2. Проверены в том числе приоритет Back, состояние страниц Workspace, очередь, PCM, анализ, импорт и выгрузка отчётов. 100 000 расчётов геометрии заняли 12,38 мс при 0 Б управляемых аллокаций. |
| LavPulse с пятизонным Workspace | Та же программа прошла с `EnableFiveZoneWorkspace=true` и ссылкой на исходники UI на SHA из таблицы. 100 000 расчётов геометрии заняли 25,27 мс при 0 Б управляемых аллокаций. |
| LavOSC | `LavOSC.Core`, `LavOSC.Modules.Wheel` и `LavOSC.Modules.Pedals` собрались. Проверка приложения и фактического ввода требует Windows. |

В среде с SDK 10.0.402 параллельная сборка LavPulse завершалась `Build FAILED` без диагностик. Последовательная сборка `-m:1` и оба прогона проверок прошли. Время расчёта геометрии получено из одного прогона каждой конфигурации. Сборку Windows и Android библиотеки подтверждает CI указанного SHA. Нужны замеры на устройствах для оценки навигации и FPS, долгой работы аудиовыхода, underruns, удерживаемой памяти и анализа пользовательских треков. Подтверждённое ограничение LavPulse на этом срезе — пять зон доступны в исходниках и выключены в сборке с пакетом по умолчанию.

Для повтора используйте checkout указанных SHA. Команды для UI выполняются из корня библиотеки.

```bash
dotnet test tests/Laveyana.Maui.UI.Tests/Laveyana.Maui.UI.Tests.csproj -c Release -m:1
dotnet pack src/Laveyana.Maui.UI/Laveyana.Maui.UI.csproj -c Release --no-build
```

Из корня LavPulse, рядом с checkout библиотеки.

```bash
ui_source="$(cd ../Laveyana.Maui.UI && pwd)"
checks=tests/Laveyana.Audio.Playback.Checks/Laveyana.Audio.Playback.Checks.csproj
audit_dir="$(mktemp -d)"
dotnet build "$checks" -c Release -m:1 -o "$audit_dir/package"
dotnet "$audit_dir/package/Laveyana.Audio.Playback.Checks.dll"
dotnet build "$checks" -c Release -m:1 -o "$audit_dir/source" \
  -p:EnableFiveZoneWorkspace=true -p:LaveyanaMauiUiSource="$ui_source"
dotnet "$audit_dir/source/Laveyana.Audio.Playback.Checks.dll"
```

Из корня LavOSC.

```bash
dotnet build src/LavOSC.Modules.Wheel/LavOSC.Modules.Wheel.csproj -c Release
dotnet build src/LavOSC.Modules.Pedals/LavOSC.Modules.Pedals.csproj -c Release
```

## Синтетическая нагрузка LavPulse

Три прогона каждого сценария в отдельных процессах на AMD EPYC 9V74, среде доступны 9 логических CPU. Указана медиана результатов трёх прогонов. `stress` обрабатывает 60 000 блоков PCM с переходами и перемотками как можно быстрее. `analysis-memory` анализирует два синтетических трека по 120 секунд.

| Сценарий | Время | Пиковая RSS | Аллокации |
| --- | --- | --- | --- |
| `stress 60000 0 0` | P99 / P99.9 0,024 / 0,090 мс на чтение | 50,30 МиБ | 5,626 Б на чтение |
| `stress 60000 2 1` | P99 / P99.9 0,051 / 0,198 мс на чтение | 71,13 МиБ | 5,971 Б на чтение |
| `analysis-memory 2 standard` | 618,7 мс на два трека | 48,39 МиБ | 6,83 МиБ суммарно, 0,46 МиБ живых управляемых объектов после GC |

В нагрузочных прогонах завершилось 8–11 анализов и 38–51 экспорт. Блоков дольше номинального бюджета 21,33 мс было 0 из 60 000 в каждом прогоне. SHA-256 PCM совпал во всех шести запусках `stress` (`0FC95C175F371F2F98BAE9A039663B413578A34E6A05ACA3001BA6AC265F1D47`). Тест проигрывания отдельно зафиксировал 168 Б на первом блоке кроссфейда и 0 Б на штатных блоках. Значения из Linux-среды служат ориентиром для повторного прогона того же harness с тем же SDK и нагрузкой. Допуски для Windows и Android определяются по замерам на целевых устройствах.

```bash
bench_dir="$(mktemp -d)"
dotnet build tools/benchmark/LavPulse.Benchmarks.csproj -c Release -m:1 -o "$bench_dir"
bench="$bench_dir/Laveyana.Audio.Playback.Checks.dll"
for run in 1 2 3; do
  dotnet "$bench" stress 60000 0 0
  dotnet "$bench" stress 60000 2 1
  dotnet "$bench" analysis-memory 2 standard
done
```
