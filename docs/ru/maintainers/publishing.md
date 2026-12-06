# Публикация через GitHub и NuGet

[English](../../en/maintainers/publishing.md) | Русский · [Документация](../README.md)

## GitHub

1. Разрешите workflow в **Settings → Actions → General**. Если правила `master` требуют обязательных проверок, выберите точные имена задач из последнего Verify, включая NUnit и Windows WinUI + NuGet smoke.
2. Создайте окружение `nuget-release`. Для него можно включить ручное подтверждение.
3. Установите переменную Actions `NUGET_USERNAME` в точное имя пользователя NuGet.org.

## NuGet Trusted Publishing

Публикация использует короткоживущий OIDC. Настройте политику Trusted Publishers в NuGet.org для владельца `ivmu5`, GitHub-репозитория `Laveyana.Maui.UI`, workflow `publish-nuget.yml` и окружения `nuget-release`. Проверьте все три идентификатора — `Laveyana.Maui.UI`, `Laveyana.Maui.UI.Windows` и `Laveyana.Maui.UI.Android`. Если NuGet требует отдельной регистрации или резервирования нового идентификатора, выполните это до выпуска. [NuGet Trusted Publishing](https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing)

## Автоматический выпуск

1. Назначьте новый `LaveyanaVersion` в `Directory.Build.props` по [правилам версионирования](versioning.md).
2. Объедините изменения с `master`. Успешный Verify по событию push для актуального коммита master запускает Publish NuGet. Проверки PR, неуспешные и устаревшие прогоны не публикуют пакеты.
3. Если тега версии ещё нет, workflow создаёт GitHub Release на проверенном SHA, отмечает глобальную версию 0 как предварительную и сразу переходит к сборке и публикации. Все три пакета проверяются до OIDC-входа; основное ядро отправляется первым.
4. Существующий опубликованный релиз пропускается при следующих Verify. Тег без опубликованного релиза требует проверки. При ошибке публикации повторите неуспешные задачи или вручную запустите Publish NuGet на master с существующим тегом релиза; новый тег не создаётся. Ручная публикация GitHub Release также поддерживается.

При включении автоматической публикации уже назначенная, но ещё не выпущенная версия будет опубликована после успешного Verify. Используйте один номер для всех пакетов. Не переиспользуйте опубликованный номер для другого кода.

Extended Regression, проверки устройств и совместимость приложений остаются проверками готовности перед слиянием изменения версии; они не являются автоматическими условиями публикации. Окружение `nuget-release` может требовать ручного подтверждения. После выпуска проверьте все три идентификатора на NuGet.org. [Готовность V1](v1-release-readiness.md) · [Проверки на устройствах](v1-stress-device-verification.md)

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
- Перед слиянием изменения версии Extended Regression запускается вручную.
- Verify может собирать пакеты для инспекции. Publish NuGet запускается после успешного Verify на master для невыпущенной версии, публикации GitHub Release или явного повторного запуска. Тег `v<version>` должен точно совпадать с версией исходников. Месяц состоит из двух цифр, порядковый номер выпуска записывается без ведущих нулей.

Разрешение `id-token: write` доступно задаче публикации в окружении `nuget-release`. Android-пакет собирается отдельной задачей Linux. Добавьте его идентификатор в политику Trusted Publishing.
