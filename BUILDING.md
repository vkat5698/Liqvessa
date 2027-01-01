# Build Liqvessa 0.8.52 · Сборка Liqvessa 0.8.52

[Русский](#сборка) · [English](#build) · [Checks / Проверки](#checks--проверки) · [License / Лицензия](#license--лицензия)

## Сборка

Собирайте в Windows x64. В таблице ниже указаны проверенные версии. Добавьте инструменты в `PATH`, откройте PowerShell 7 в корне проекта и выполните одну из команд ниже. Для первой сборки нужен доступ к NuGet. Сценарий компилирует оба набора шейдеров, компоненты C++ и приложения .NET. Он не устанавливает программу и не меняет оформление Windows.

Готовая программа находится в `artifacts/app`. Вариант с `-Installer` дополнительно создаёт установщик в `artifacts`. Перед повторной сборкой перенесите папку `artifacts` в другое место. Так старые файлы не попадут в новый установщик.

## Build

Use an x64 Windows machine. Put the tools on `PATH` and run one of the commands below from the repository root in PowerShell 7. The first restore needs access to NuGet. The script compiles both shader sets, the native components and the .NET applications. It does not install Liqvessa or apply a theme.

| Tool / Инструмент | Tested with / Проверено | Required for / Назначение |
| --- | --- | --- |
| [PowerShell](https://github.com/PowerShell/PowerShell/releases) | 7.7.0 (7.4+) | `pwsh.exe` |
| [.NET SDK](https://dotnet.microsoft.com/download/dotnet/8.0) | 8.0.428 x64 | `dotnet.exe` · [global.json](global.json) |
| [llvm-mingw](https://github.com/mstorsjo/llvm-mingw/releases) | 20261117 UCRT x86_64 | `clang.exe`, `clang++.exe`, `llvm-windres.exe` from the same bin directory |
| [Inno Setup](https://jrsoftware.org/isdl.php) | 6.7.4 | `ISCC.exe` · installer only / только для установщика |

**App / Программа**

```powershell
pwsh -NoProfile -File ./build.ps1
```

**App and installer / Программа с установщиком**

```powershell
pwsh -NoProfile -File ./build.ps1 -Installer
```

Find the self-contained app in `artifacts/app` and the optional installer in `artifacts`. Move the `artifacts` directory aside before rebuilding to keep stale files out of the installer.

## Checks / Проверки

Run each check in a new process after building. Each exits with an error on failure. The first check uses temporary windows, the second simulates shell surfaces and the third checks local and remote capture policy in an isolated profile. Real Windows 10 and AnyDesk sessions still need visual testing.

После сборки выполните каждую проверку в отдельном процессе. Проверки используют временные окна, имитацию оболочки и изолированный профиль. Для оценки изображения нужны отдельные прогоны в Windows 10 и через AnyDesk.

```powershell
pwsh -NoProfile -File ./tests/Test-ClassicExplorer.ps1
pwsh -NoProfile -File ./tests/Test-ClassicTaskbar.ps1
pwsh -NoProfile -File ./tests/Test-Remote.ps1
```

## Source map / Структура

| Path | Purpose / Назначение |
| --- | --- |
| [src/Liqvessa.Studio](src/Liqvessa.Studio) | WinUI editor, preview and live background · Редактор, демонстрация и живой фон |
| [src/Liqvessa.Core](src/Liqvessa.Core) | Profiles and validation · Профили и их проверка |
| [src/Liqvessa.Agent](src/Liqvessa.Agent) and [Runtime](src/Liqvessa.Runtime) | Applying styles, compatibility and recovery · Применение, совместимость и восстановление |
| [native](native) | Explorer, shell, Direct3D and HLSL · Проводник, оболочка и рендеринг |
| [installer](installer) | Per-user setup and cleanup · Установка и удаление для текущего пользователя |
| [Brand.ps1](Brand.ps1) | Optional regeneration of artwork · Перезаписывает исходную графику, для сборки не требуется |

**Shell changes.** Test changes to Explorer, Start or the taskbar in a disposable Windows session. These components can load libraries into shell processes. Exercise restore and uninstall, then check the next sign-in if removal was deferred. Older internal names in profile paths and process communication preserve compatibility.

**Изменения оболочки.** Проверяйте Проводник, «Пуск» и панель задач в отдельной тестовой системе. Библиотеки могут загружаться в процессы оболочки. Проверьте восстановление и удаление, а при отложенном удалении также следующий вход в Windows. Старые внутренние имена в путях профилей и обмене данными сохранены для совместимости.

## License / Лицензия

Liqvessa's own source and artwork are under the [MIT License](LICENSE). Third-party software retains its own terms. The build includes the [MinHook and HDE notices](native/third_party/minhook/LICENSE.txt) with the app. Review the licenses of the [.NET runtime](https://github.com/dotnet/runtime), [Windows App SDK](https://www.nuget.org/packages/Microsoft.WindowsAppSDK/1.8.260921001), [Windows SDK BuildTools](https://www.nuget.org/packages/Microsoft.Windows.SDK.BuildTools/10.0.26100.4654), [Win2D](https://www.nuget.org/packages/Microsoft.Graphics.Win2D/1.3.2) and their dependencies before redistributing binaries.

Собственный код и графика Liqvessa доступны по [MIT](LICENSE). У сторонних компонентов свои условия. При распространении сборок сохраните уведомления об авторских правах и проверьте условия используемых пакетов.
