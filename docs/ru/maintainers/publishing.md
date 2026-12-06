# Публикация через GitHub и NuGet

[English](../../en/maintainers/publishing.md) | Русский · [Документация](../README.md)

## GitHub

1. Разрешите workflow в **Settings → Actions → General**. Если правила `master` требуют обязательных проверок, выберите точные имена задач из последнего Verify, включая NUnit и Windows WinUI + NuGet smoke.
2. Создайте окружение `nuget-release`. Для него можно включить ручное подтверждение.
3. Установите переменную Actions `NUGET_USERNAME` в точное имя пользователя NuGet.org.

## NuGet Trusted Publishing

Публикация использует короткоживущий OIDC. Настройте политику Trusted Publishers в NuGet.org для владельца `ivmu5`, GitHub-репозитория `Laveyana.Maui.UI`, workflow `publish-nuget.yml` и окружения `nuget-release`. Проверьте все три идентификатора — `Laveyana.Maui.UI`, `Laveyana.Maui.UI.Windows` и `Laveyana.Maui.UI.Android`. Если NuGet требует отдельной регистрации или резервирования нового идентификатора, выполните это до выпуска. [NuGet Trusted Publishing](https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing)

## Подготовка кандидата

Обычные PR, Verify, Extended Regression и объединение в `master` проверяют исходники и кандидаты. Публикацию запускает отдельно опубликованный GitHub Release. S09 отключил автоматический выпуск после Verify.

CI собирает три кандидата и проверяет структуру архивов, метаданные, единую версию, зависимости платформенных пакетов и расположение анализатора. До публикации кандидаты не должны распространяться как выпущенные пакеты. Первая версия исходников V1 — `1.26.12.1`. Для каждого нового выпуска назначайте версию отдельным PR.

До выпуска V1 пройдите проверки готовности и устройств. Проверьте политику NuGet, окружение и `NUGET_USERNAME`. Для кандидатов используйте Verify. Workflow публикации предназначен для согласованного выпуска. [Готовность V1](v1-release-readiness.md) · [Проверки на устройствах](v1-stress-device-verification.md)

## Согласованный выпуск

1. Обновите `LaveyanaVersion` в `Directory.Build.props` по схеме `v.YY.MM.vv`, например `0.26.11.1`. Порядковый номер назначается при выпуске. В новом месяце порядковый номер начинается с `1`. [Правила версионирования](versioning.md)
2. Дождитесь успешного Verify на `master` и вручную запустите Extended Regression перед первым публичным выпуском. Обе проверки должны пройти, включая сборки целевых платформ.
3. Создайте аннотированный тег `v<version>`, например `v0.26.11.1`, на утверждённом коммите `master`.
4. Опубликуйте GitHub Release для этого тега. Глобальную версию `0` отмечайте в GitHub как **Pre-release**. В NuGet предварительный статус определяется по номеру и суффиксу версии независимо от отметки GitHub.
5. GitHub Actions проверяет тег, версию, историю коммита и тесты. Он собирает платформенных потребителей, упаковывает три пакета и публикует основной пакет перед Windows и Android. Workflow учитывает нормализацию месяцев `01`–`09` в NuGet.
6. Проверьте появление всех трёх пакетов на NuGet.org и их статус проверки.

## Команды локальной проверки

```powershell
dotnet --info
dotnet workload install maui-windows
dotnet restore tests/Laveyana.Maui.UI.Tests/Laveyana.Maui.UI.Tests.csproj
dotnet test tests/Laveyana.Maui.UI.Tests/Laveyana.Maui.UI.Tests.csproj -c Release
dotnet build src/Laveyana.Maui.UI.Windows/Laveyana.Maui.UI.Windows.csproj -c Release
dotnet pack src/Laveyana.Maui.UI/Laveyana.Maui.UI.csproj -c Release -o artifacts/nuget
dotnet pack src/Laveyana.Maui.UI.Windows/Laveyana.Maui.UI.Windows.csproj -c Release -o artifacts/nuget
```

Linux запускает переносимые тесты без Windows workload. Для iOS и Mac Catalyst нужны macOS и Xcode. Extended Regression собирает Apple-потребителя раз в месяц и при ручном запуске.

## Политика CI

- Для PR и `master` выполняются быстрые проверки.
- Первого числа каждого месяца Extended Regression повторяет тесты UI и Core пять раз и собирает Android и Apple smoke-потребителей.
- Перед выпуском Extended Regression запускается вручную.
- Verify может собирать пакеты для инспекции. Публикация начинается после опубликованного GitHub Release с тегом `v<version>`, точно совпадающим с версией исходников. Месяц состоит из двух цифр, порядковый номер выпуска записывается без ведущих нулей.

Разрешение `id-token: write` доступно задаче публикации в окружении `nuget-release`. Android-пакет собирается отдельной задачей Linux. Добавьте его идентификатор в политику Trusted Publishing.
