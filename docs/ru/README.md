# Документация Laveyana.Maui.UI

[English](../en/README.md) | Русский · [README проекта](../../README.ru.md)

Для первого знакомства откройте возможности платформ и руководство по интеграции. Контракты API, выпуск и история проверок разнесены по тематическим папкам.

## Начало работы

- [Обзор архитектуры](getting-started/architecture.md)
- [Возможности платформ](getting-started/platforms.md)
- [Showcase и диагностика](getting-started/v1-integration.md)
- [Заголовок окна Windows](getting-started/windowing.md)
- [Подключение и миграция приложений](getting-started/migration.md)

## Workspace и навигация

- [Сервис навигации окна](workspace/v1-navigation-service.md)
- [Обработчики и завершение навигации](workspace/v1-navigation-reentrancy.md)
- [Надёжность ввода и отрисовки](workspace/v1-input-rendering.md)
- [Секции и удержание представлений страницы](workspace/v1-workspace-lifecycle.md)
- [Владение и завершение Workspace](workspace/v1-workspace-shutdown.md)

## Состояние и сохранение

- [Владение наблюдаемым состоянием](state/v1-state-ownership.md)
- [Производительность состояния и проекций](state/v1-state-collections-performance.md)
- [Неизменяемые страницы коллекций](state/v1-collection-pages.md)
- [Подключение автоматического сохранения](state/v1-persistence-integration.md)
- [Безопасное завершение сохранения](state/v1-persistence-shutdown.md)
- [Очередь сохранения и регулирование потока изменений](state/v1-persistence-backpressure.md)

## Фоновые задания

- [Разрешения и контрольные точки](background-jobs/v1-resource-optimization.md)
- [Отмена и завершение планировщика](background-jobs/v1-scheduler-reliability.md)

## Контролы и отображение

- [Источник кадров и списки фиксированной высоты](controls/frame-scheduler-and-lists.md)
- [Общие графические контролы и жесты](controls/shared-display-controls.md)
- [Закрытие оверлеев и фокус](controls/v1-overlay-reliability.md)
- [Лимиты, группы и накопление уведомлений](controls/v1-notification-capacity.md)
- [Числовой ввод и правила диапазонов](controls/v1-number-input.md)

## Проверка и выпуск

- [Диагностика генератора моделей](maintainers/generator-diagnostics.md)
- [Нагрузочные и аппаратные проверки](maintainers/v1-stress-device-verification.md)
- [Готовность V1 и состав API](maintainers/v1-release-readiness.md)
- [Правила версионирования](maintainers/versioning.md)
- [Публикация через GitHub и NuGet](maintainers/publishing.md)

## История и измерения

- [Исходный срез V1](history/v1-baseline.md)
- [Результаты и измерения аудита V1](history/v1-audit.md)
- [Аудит и измерения 1.26.12.2](history/v1.26.12.2-audit.md)
- [Ранние проверки сборки и публикации](history/verification.md)
