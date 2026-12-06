# Подготовка GitHub и NuGet

## GitHub

1. Создать публичный репозиторий `ivmu5/Laveyana.Maui.UI` с веткой `master`. Файлы README, .gitignore, MIT уже в архиве — не создавать конфликтующие шаблоны.
2. Распаковать содержимое архива в корень репозитория и закоммитить.
3. В **Settings → Actions → General** разрешить запуск workflows, в правилах защиты `master` потребовать успешные `Verify / NUnit` и `Verify / Windows WinUI + NuGet smoke` (наименования проверить после первого запуска).
4. Создать Environment `nuget-release`; при желании включить required reviewers.
5. Добавить Actions variable `NUGET_USERNAME` — точное имя пользователя NuGet.org (не секретный API-ключ).

## NuGet Trusted Publishing

Используется такой же принцип, как у `Laveyana.Security`: короткоживущий OIDC, без постоянного API-ключа в secrets. См. [документацию NuGet](https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing).

В NuGet.org в настройках Trusted Publishers создать политику для владельца `ivmu5`, GitHub repository `Laveyana.Maui.UI`, workflow `publish-nuget.yml`, environment `nuget-release`. Убедиться, что политика покрывает **все три** Package ID (`Laveyana.Maui.UI`, `Laveyana.Maui.UI.Windows`, `Laveyana.Maui.UI.Android`). Если NuGet требует индивидуальную регистрацию для каждого идентификатора, зарегистрировать все три. Для новых имён пакетов может потребоваться операция резервирования/первичного выпуска на стороне NuGet.org.

## Подготовка без выпуска

Обычные PR, Verify, Extended Regression и объединение в master не создают GitHub Release и не отправляют пакеты в NuGet. Автоматический выпуск после Verify удалён в S09. Workflow Publish NuGet запускается только при явно опубликованном GitHub Release; до этого шага версия, тег и публикация остаются отдельным решением владельца репозитория.

CI собирает три пакета, проверяет их структуру, метаданные, единую версию, зависимости платформенных пакетов и расположение генератора. Артефакты подготовки с текущей версией 0.26.12.3 не предназначены для распространения: их содержимое новее одноимённого опубликованного пакета. Для фактического выпуска назначьте новую версию в отдельном PR.

Перед первым V1 пройдите [проверки готовности](v1-release-readiness.md) и [проверки устройств](v1-stress-device-verification.md). Проверьте Environment, Trusted Publishers и NUGET_USERNAME; желательно потребовать ручное подтверждение окружения. Не запускайте Publish NuGet для артефактов подготовки.

## Выпуск (только по отдельному решению)

1. При готовности обновить `LaveyanaVersion` в `Directory.Build.props` по схеме `v.YY.MM.vv` (пример: `0.26.11.1`). Месячный счётчик увеличивается **только при публикации очередного релиза** и сбрасывается на `1` в новом месяце. См. [правила](versioning.ru.md).
2. Дождаться успешного Verify на `master` и **обязательно** запустить Extended Regression вручную перед первым публичным релизом. Оба workflow должны пройти, включая платформенные компиляции.
3. Создать annotated tag `v<version>`, например `v0.26.11.1`, на коммите `master`.
4. Создать и **опубликовать** GitHub Release по этому тегу. При глобальной версии `0` обязательно отметить его как **Pre-release**. Это отметка GitHub; NuGet сам по себе не считает числовую версию `0.*` предварительной.
5. GitHub Actions проверит точный Git-тег, схему `v.YY.MM.vv`, ветку и тесты, затем скомпилирует Windows-пакет, упакует три NuGet и опубликует **сначала основной пакет, затем Windows и Android**. Для месяцев `01`–`09` имя NuGet-пакета проверяется с учётом нормализации ведущего нуля.
6. Проверить появление и статус проверки трёх пакетов в NuGet.org.

## Команды для локальной проверки

```powershell
dotnet --info
dotnet workload install maui-windows
dotnet restore tests/Laveyana.Maui.UI.Tests/Laveyana.Maui.UI.Tests.csproj
dotnet test tests/Laveyana.Maui.UI.Tests/Laveyana.Maui.UI.Tests.csproj -c Release
dotnet build src/Laveyana.Maui.UI.Windows/Laveyana.Maui.UI.Windows.csproj -c Release
dotnet pack src/Laveyana.Maui.UI/Laveyana.Maui.UI.csproj -c Release -o artifacts/nuget
dotnet pack src/Laveyana.Maui.UI.Windows/Laveyana.Maui.UI.Windows.csproj -c Release -o artifacts/nuget
```

На Linux можно запускать тесты основного пакета без Windows-сборки. Apple (iOS/Mac Catalyst) требует macOS и Xcode; проверка сборки по умолчанию раз в месяц и вручную через Extended Regression.

## Политика CI

- PR и `master`: быстрые проверки, **без публикации**.
- 1-го числа каждого месяца: пять прогонов UI и Core тестов, Android + Apple smoke.
- Ручной регрессионный прогон — перед релизом.
- Нет ежедневных nightly.
- Успешный `Verify` после объединения PR в `master` не запускает выпуск. Проверка кандидатов не имеет разрешений на публикацию.
- Опубликованный вручную GitHub Release → OIDC NuGet, только при точном совпадении тега `v<version>` с версией исходников. Месяц в теге всегда двузначный; номер выпуска без ведущих нулей.

Для защиты от ошибочного выпуска разрешения `id-token: write` есть только в job публикации, запущенной в `nuget-release`.

Android-пакет собирается отдельным Linux job. До релиза добавьте новый Package ID в доверенную политику NuGet, иначе публикация платформенного пакета может завершиться ошибкой.
