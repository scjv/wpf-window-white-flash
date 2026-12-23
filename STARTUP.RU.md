# Как WPF показывает окно

[English version](STARTUP.md) · [Белая вспышка и её исправление](README.RU.md)

Справочник по первому показу окна WPF на .NET 10: что делает каждый поток, когда и по каким флагам видно, как далеко
дошёл показ. Времена измерены, порядок сверен с исходниками WPF.

- Содержимое размечено, а его рисование записано ещё **до** показа окна, но первый кадр с ним уходит потоку
  рендеринга только внутри `WM_SIZE`.
- **С активацией** `WM_SIZE` приходит после работы активации, примерно на 47-й мс. DWM начинает рисовать окно
  примерно на 39-й мс и поэтому сначала показывает незакрашенную белую поверхность: здесь в 8 запусках из 10.
- **Без активации** `WM_SIZE` приходит на 3-й мс, и кадр готов задолго до того, как DWM рисует окно: белого нет ни
  в одном из 10 запусков.

## С активацией

![Шаги первого показа по потокам, с активацией](diagrams/startup-activated.ru.svg)

## Без активации (`ShowActivated = false`)

![Шаги первого показа по потокам, без активации](diagrams/startup-no-activation.ru.svg)

Шкала вверху каждой схемы дана в масштабе, строки под ней нет. Времена — медианы 10 запусков в миллисекундах от
момента, когда окно получило `WS_VISIBLE`; жёлтая строка — первый записанный кадр окна. `RT` — это
`HwndTarget._isRenderTargetEnabled`. Столбцы флагов показывают значения, прочитанные в перечисленных событиях, а не между
ними. Когда именно поток рендеринга выводит кадр, не измерено: известны только commit до этого и кадр DWM после.

## По каким флагам видно состояние

| Флаг | С активацией | Без неё | Что означает |
| --- | --- | --- | --- |
| `Window.IsVisible` | true с `Measure` (−157 мс) | так же (−162 мс) | WPF собирается показать окно. На экране ещё ничего нет |
| `IsWindowVisible` (`WS_VISIBLE`) | true на 0 мс | так же | Win32 считает окно видимым. DWM рисует его примерно через 35–39 мс |
| `Window.IsLoaded` | true на 50-й мс | true на 5-й мс | Раскладка готова, кадр ещё не отправлен |
| `HwndTarget._isRenderTargetEnabled` | 1 уже в `WM_ACTIVATE` (5 мс) | 1 в `WM_SIZE` (3 мс), в `WM_NCPAINT` ещё 0 | Потоку рендеринга можно рисовать в окно. `WM_SHOWWINDOW` [включает](https://github.com/dotnet/wpf/blob/2565b0112868a77d29992c86a0c695c9d4d6d7fb/src/Microsoft.DotNet.Wpf/src/PresentationCore/System/Windows/InterOp/HwndTarget.cs#L1959-L1965), перемещение или изменение размера [выключает](https://github.com/dotnet/wpf/blob/2565b0112868a77d29992c86a0c695c9d4d6d7fb/src/Microsoft.DotNet.Wpf/src/PresentationCore/System/Windows/InterOp/HwndTarget.cs#L1941-L1954) между `WM_WINDOWPOSCHANGING` и `WM_WINDOWPOSCHANGED` |
| `MediaContext._needToCommitChannel` | 1 только в моменты commit (−164, 52, 62 мс) | так же (−168, 8, 15 мс) | Кадр собран, но ещё не отправлен; [ставится после сборки](https://github.com/dotnet/wpf/blob/2565b0112868a77d29992c86a0c695c9d4d6d7fb/src/Microsoft.DotNet.Wpf/src/PresentationCore/System/Windows/Media/MediaContext.cs#L2063), [снимается отправкой](https://github.com/dotnet/wpf/blob/2565b0112868a77d29992c86a0c695c9d4d6d7fb/src/Microsoft.DotNet.Wpf/src/PresentationCore/System/Windows/Media/MediaContext.cs#L2175) |
| `MediaContext._interlockState` | всё время `Disabled` | так же | Ждёт ли UI-поток ответа о выведенном кадре. Включает его [только анимация или подписчик `CompositionTarget.Rendering`](https://github.com/dotnet/wpf/blob/2565b0112868a77d29992c86a0c695c9d4d6d7fb/src/Microsoft.DotNet.Wpf/src/PresentationCore/System/Windows/Media/MediaContext.cs#L550-L572), поэтому подписка ради наблюдения за запуском меняет сам запуск |
| `MediaContext.CompleteRender()` | по вызову | по вызову | Не флаг, а внутренний метод: [возвращается, когда выведен последний кадр](https://github.com/dotnet/wpf/blob/2565b0112868a77d29992c86a0c695c9d4d6d7fb/src/Microsoft.DotNet.Wpf/src/PresentationCore/System/Windows/Media/MediaContext.cs#L2206). Им пользуется `FirstFrameCloak` |
| `DWMWA_CLOAKED` | по запросу | по запросу | Скрывает ли DWM окно, хотя `WS_VISIBLE` стоит |

Имена с подчёркиванием — закрытые поля, они читаются через reflection; в другой версии WPF их может не быть.
`ContentRendered` не означает, что кадр уже на экране: WPF [ставит его в очередь с приоритетом `Input`](https://github.com/dotnet/wpf/blob/2565b0112868a77d29992c86a0c695c9d4d6d7fb/src/Microsoft.DotNet.Wpf/src/PresentationFramework/System/Windows/Window.cs#L3523-L3541).
Здесь оно пришло через 34 мс после появления содержимого с активацией и на 19 мс **раньше** него без активации.

## Что меняет ход показа

| Настройка | На что влияет | Результат |
| --- | --- | --- |
| `ShowActivated = false` | Нет активации между показом и `WM_SIZE` | Первый кадр уходит на 8-й мс вместо 52-й; белого нет |
| `RenderOptions.ProcessRenderMode = SoftwareOnly` | Ожидание Direct3D в `WM_SHOWWINDOW` | 0,5 мс вместо 123; белое остаётся, 10 запусков из 10 |
| `DWMWA_CLOAK` ([исправление](README.RU.md#исправление)) | DWM не рисует окно, пока с него не снят этот флаг | Белого нет; окно появляется сразу готовым примерно через 95–120 мс, без анимации открытия |
| `WCA_REDIRECTIONBITMAP_FILL_COLOR` ([результаты](README.RU.md#windows-11-24h2-цвет-заливки-незакрашенной-поверхности)) | Цвет незакрашенной поверхности | Цвет окна вместо белого, анимация остаётся. Не документирован, Windows 11 24H2+ |
| `WS_EX_COMPOSITED` на время показа ([результаты](README.RU.md#ws_ex_composited-на-время-показа)) | Незакрашенная поверхность | Прозрачная вместо белой 11–49 мс, с тяжёлым первым кадром около 0,9 с |
| `DWMWA_TRANSITIONS_FORCEDISABLED` ([результаты](README.RU.md#что-не-работает)) | Анимация открытия | Окно на экране раньше, а белое в полную силу |
| `AllowsTransparency = true` | После `WM_SIZE` UI-поток [ждёт вывода кадра](https://github.com/dotnet/wpf/blob/2565b0112868a77d29992c86a0c695c9d4d6d7fb/src/Microsoft.DotNet.Wpf/src/PresentationCore/System/Windows/InterOp/HwndTarget.cs#L1590-L1608) | По исходникам, не измерялось |
| `WindowInteropHelper.EnsureHandle()` | HWND и `SourceInitialized` появляются раньше [раскладки](https://github.com/dotnet/wpf/blob/2565b0112868a77d29992c86a0c695c9d4d6d7fb/src/Microsoft.DotNet.Wpf/src/PresentationFramework/System/Windows/Window.cs#L5386-L5400) | По исходникам, не измерялось |

## Схемы Microsoft

Схемы, где вместе показаны потоки, времена и флаги первого показа, найти не удалось. Официальные описывают каждая свою
часть:

- [Window lifetime events](https://learn.microsoft.com/dotnet/desktop/wpf/windows/#window-lifetime-events): порядок
  событий окна, со второй схемой для показа без активации. Ближе всего к теме, но без потоков, времён и сообщений
  Win32.
- [Visual rendering behavior](https://learn.microsoft.com/dotnet/desktop/wpf/graphics-multimedia/wpf-graphics-rendering-overview#visual-rendering-behavior):
  чем отрисовка WPF отличается от Win32 и `WM_PAINT`.
- [WPF architecture](https://learn.microsoft.com/dotnet/desktop/wpf/advanced/wpf-architecture): PresentationFramework,
  PresentationCore, milcore, DirectX.

Только текстом: [WPF render thread failures](https://learn.microsoft.com/troubleshoot/developer/dotnet/framework/general/wpf-render-thread-failures)
и [The Render thread](https://learn.microsoft.com/archive/blogs/nickkramer/the-render-thread) о потоках,
[Redirecting GDI, DirectX, and WPF applications](https://learn.microsoft.com/archive/blogs/greg_schechter/redirecting-gdi-directx-and-wpf-applications)
о том, как DWM получает картинку окна (времён Vista).

## Откуда числа

```powershell
pwsh ./Run-Experiments.ps1 -Runs 10 -Name my-steps -Modes baseline,state,state+noactivate,state+software
```

Флаг `state` в FlashLab записывает больше шагов и к каждому добавляет значения флагов. Медиана, минимум и максимум
каждого шага лежат в [results/startup-steps/steps.csv](results/startup-steps/steps.csv), описание машины в
[environment.txt](results/startup-steps/environment.txt); ни один запуск не был перекрыт другим окном. Сама запись
времена заметно не сдвигает: `Loaded` приходит на 50-й мс с ней и на 51-й без неё (`baseline`).

Одна машина, лёгкое окно, тёмная тема. На другой видеокарте, под другой нагрузкой или с более тяжёлым окном времена
будут другими, а с ними и то, видно ли белое. Эффекты в таблице настроек взяты из отдельных серий на той же машине.
Ссылки на исходники ведут на WPF `release/10.0`, коммит 2565b01.
