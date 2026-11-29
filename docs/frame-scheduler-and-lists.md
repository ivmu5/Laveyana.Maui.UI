# Display source and fixed-height lists

Give a UiFrameScheduler one callback source for the owning window. On Android the factory can use UiAndroidFrameLoop.Start. Keep its dispatcher and native callback on the UI thread. Release the scheduler on window teardown. A subscription added during dispatch starts on the next tick. A subscription removed during dispatch releases its delegate and is skipped. The last active subscription disposes the clock source. Old deliveries are rejected by generation.

UiVirtualList indexes the realized viewport by row index. Surviving rows keep their existing geometry and still receive the public binder on Refresh. A scratch list stores rows that leave the viewport. Replacement snapshots are validated once. Reentrant size or data updates are handled at the next refresh pass. Unloading releases bindings and pooled rows. The pool after a viewport shrink is limited by the realized range.

The Android Showcase includes virtual list loads of 100, 1,000, 10,000 and 50,000 rows. It demonstrates the full virtual list, the notification host, the shared color picker and two display subscriptions. The existing platform consumers provide compile-time checks on Windows and Android.

## Источник кадров и список фиксированных строк

Один UiFrameScheduler владеет кадровым источником окна. Android может передавать ему UiAndroidFrameLoop.Start. Кадровые события и управление подписками выполняются на UI-потоке. Добавленный во время вызова подписчик начнёт работу на следующем кадре. Снятый подписчик освобождает делегат и уже не вызывается. Последняя подписка закрывает источник, а номер поколения отбрасывает поздние callbacks.

В UiVirtualList индекс строки заменяет временное множество видимых объектов. Геометрия остающихся строк сохраняется, вызовы bind на Refresh сохранены. При замене один раз проверяется снимок данных. Повторный запрос обновляется после текущего прохода. При выгрузке освобождаются привязки и пул, при уменьшении viewport размер пула ограничивается размером видимой области.

Демонстрационное Android-приложение показывает те же компоненты без музыкальных зависимостей. Счётчики обновлений и число прикреплённых строк подходят для проверки жизненного цикла и нагрузки. Физическую презентацию необходимо измерять средствами платформы.
