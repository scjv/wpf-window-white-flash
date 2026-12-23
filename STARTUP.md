# How WPF shows a window

[Русская версия](STARTUP.RU.md) · [The white flash and its fix](README.md)

A reference for the first show of a WPF window on .NET 10: what each thread does, when, and which flags tell how
far it has come. The times are measured; the order was checked against the WPF sources.

- The content is laid out and its drawing recorded **before** the window is shown, but the first frame with it is
  sent to the render thread only inside `WM_SIZE`.
- **With activation**, `WM_SIZE` arrives after the activation work, at about 47 ms. DWM starts drawing the window at
  about 39 ms, so it first draws the unpainted white surface: in 8 of 10 starts here.
- **Without activation**, `WM_SIZE` comes at 3 ms and the frame is ready long before DWM draws the window: no white
  in 10 of 10 starts.

## With activation

![Steps of the first show by thread, with activation](diagrams/startup-activated.svg)

## Without activation (`ShowActivated = false`)

![Steps of the first show by thread, without activation](diagrams/startup-no-activation.svg)

The bar at the top of each diagram is to scale, the rows below it are not. Times are medians of 10 starts, in
milliseconds from the moment the window got `WS_VISIBLE`; the yellow row is the first recorded frame of the
window. `RT` is `HwndTarget._isRenderTargetEnabled`. The flag columns show the values read at the listed events, not
between them. When the render thread presents is not measured: only the commit before it and the DWM frame after it
are known.

## Flags that show the state

| Flag | With activation | Without | What it means |
| --- | --- | --- | --- |
| `Window.IsVisible` | true from `Measure` (−157 ms) | same (−162 ms) | WPF is going to show the window. Nothing is on screen yet |
| `IsWindowVisible` (`WS_VISIBLE`) | true at 0 ms | same | Win32 counts the window as visible. DWM draws it about 35–39 ms later |
| `Window.IsLoaded` | true at 50 ms | true at 5 ms | Layout is done; the frame is not sent yet |
| `HwndTarget._isRenderTargetEnabled` | 1 by `WM_ACTIVATE` (5 ms) | 1 at `WM_SIZE` (3 ms), still 0 in `WM_NCPAINT` | The render thread may draw into the window. `WM_SHOWWINDOW` [turns it on](https://github.com/dotnet/wpf/blob/2565b0112868a77d29992c86a0c695c9d4d6d7fb/src/Microsoft.DotNet.Wpf/src/PresentationCore/System/Windows/InterOp/HwndTarget.cs#L1959-L1965), a move or resize [turns it off](https://github.com/dotnet/wpf/blob/2565b0112868a77d29992c86a0c695c9d4d6d7fb/src/Microsoft.DotNet.Wpf/src/PresentationCore/System/Windows/InterOp/HwndTarget.cs#L1941-L1954) between `WM_WINDOWPOSCHANGING` and `WM_WINDOWPOSCHANGED` |
| `MediaContext._needToCommitChannel` | 1 only at the commits (−164, 52, 62 ms) | same (−168, 8, 15 ms) | A frame is built but not yet sent; [set after rendering](https://github.com/dotnet/wpf/blob/2565b0112868a77d29992c86a0c695c9d4d6d7fb/src/Microsoft.DotNet.Wpf/src/PresentationCore/System/Windows/Media/MediaContext.cs#L2063), [cleared by the commit](https://github.com/dotnet/wpf/blob/2565b0112868a77d29992c86a0c695c9d4d6d7fb/src/Microsoft.DotNet.Wpf/src/PresentationCore/System/Windows/Media/MediaContext.cs#L2175) |
| `MediaContext._interlockState` | `Disabled` all the time | same | Whether the UI thread waits for the render thread to report a present. [Only an animation or a `CompositionTarget.Rendering` subscriber](https://github.com/dotnet/wpf/blob/2565b0112868a77d29992c86a0c695c9d4d6d7fb/src/Microsoft.DotNet.Wpf/src/PresentationCore/System/Windows/Media/MediaContext.cs#L550-L572) starts it, so a subscriber added to watch the startup changes the startup |
| `MediaContext.CompleteRender()` | on call | on call | Not a flag: an internal method that [returns after the last frame is presented](https://github.com/dotnet/wpf/blob/2565b0112868a77d29992c86a0c695c9d4d6d7fb/src/Microsoft.DotNet.Wpf/src/PresentationCore/System/Windows/Media/MediaContext.cs#L2206). `FirstFrameCloak` uses it |
| `DWMWA_CLOAKED` | on query | on query | Whether DWM hides the window although `WS_VISIBLE` is set |

The names with an underscore are private fields, read through reflection; another WPF version may not have them.
`ContentRendered` is not a sign that the frame is on screen: WPF [posts it with `Input` priority](https://github.com/dotnet/wpf/blob/2565b0112868a77d29992c86a0c695c9d4d6d7fb/src/Microsoft.DotNet.Wpf/src/PresentationFramework/System/Windows/Window.cs#L3523-L3541), here
34 ms after the content appeared with activation and 19 ms **before** it without.

## Settings that change the course

| Setting | What it changes | Result |
| --- | --- | --- |
| `ShowActivated = false` | No activation between the show and `WM_SIZE` | First frame sent at 8 ms instead of 52; no white |
| `RenderOptions.ProcessRenderMode = SoftwareOnly` | The wait for Direct3D in `WM_SHOWWINDOW` | 0.5 ms instead of 123; still white, 10 of 10 starts |
| `DWMWA_CLOAK` ([the fix](README.md#the-fix)) | DWM does not draw the window until it is uncloaked | No white; the window appears complete after about 95–120 ms, without the open animation |
| `WCA_REDIRECTIONBITMAP_FILL_COLOR` ([results](README.md#windows-11-24h2-the-fill-colour-of-the-unpainted-surface)) | The colour of the unpainted surface | The window colour instead of white, animation kept. Undocumented, Windows 11 24H2+ |
| `WS_EX_COMPOSITED` during the show ([results](README.md#ws_ex_composited-during-the-show)) | The unpainted surface | Transparent instead of white for 11–49 ms, about 0.9 s with an expensive first frame |
| `DWMWA_TRANSITIONS_FORCEDISABLED` ([results](README.md#what-does-not-work)) | The open animation | The window is on screen sooner, and the white at full strength |
| `AllowsTransparency = true` | After `WM_SIZE` the UI thread [waits until the frame is presented](https://github.com/dotnet/wpf/blob/2565b0112868a77d29992c86a0c695c9d4d6d7fb/src/Microsoft.DotNet.Wpf/src/PresentationCore/System/Windows/InterOp/HwndTarget.cs#L1590-L1608) | From the sources, not measured |
| `WindowInteropHelper.EnsureHandle()` | The HWND and `SourceInitialized` come before [the layout](https://github.com/dotnet/wpf/blob/2565b0112868a77d29992c86a0c695c9d4d6d7fb/src/Microsoft.DotNet.Wpf/src/PresentationFramework/System/Windows/Window.cs#L5386-L5400) | From the sources, not measured |

## Diagrams by Microsoft

No diagram with the threads, times and flags of the first show was found. The official ones each cover a part:

- [Window lifetime events](https://learn.microsoft.com/dotnet/desktop/wpf/windows/#window-lifetime-events): the order
  of the window events, with a second diagram for a window shown without activation. The closest one; no threads,
  times or Win32 messages.
- [Visual rendering behavior](https://learn.microsoft.com/dotnet/desktop/wpf/graphics-multimedia/wpf-graphics-rendering-overview#visual-rendering-behavior):
  how WPF rendering differs from Win32 and `WM_PAINT`.
- [WPF architecture](https://learn.microsoft.com/dotnet/desktop/wpf/advanced/wpf-architecture): PresentationFramework,
  PresentationCore, milcore, DirectX.

In text only: [WPF render thread failures](https://learn.microsoft.com/troubleshoot/developer/dotnet/framework/general/wpf-render-thread-failures)
and [The Render thread](https://learn.microsoft.com/archive/blogs/nickkramer/the-render-thread) on the threads,
[Redirecting GDI, DirectX, and WPF applications](https://learn.microsoft.com/archive/blogs/greg_schechter/redirecting-gdi-directx-and-wpf-applications)
on how DWM gets the picture of a window (Vista era).

## Where the numbers come from

```powershell
pwsh ./Run-Experiments.ps1 -Runs 10 -Name my-steps -Modes baseline,state,state+noactivate,state+software
```

The `state` flag of FlashLab logs more steps and adds the flags to each. The median, minimum and maximum of every step
are in [results/startup-steps/steps.csv](results/startup-steps/steps.csv), the machine in
[environment.txt](results/startup-steps/environment.txt); no start was covered by another window. The logging does
not visibly shift the times: `Loaded` came at 50 ms with it and at 51 ms without (`baseline`).

One machine, a light window and the dark theme. Another graphics card, load or a heavier window changes the times, and
with them whether the white is seen. The effects in the settings table come from separate runs on the same machine.
The source links point to WPF `release/10.0` at 2565b01.
