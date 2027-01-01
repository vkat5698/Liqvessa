<div align="center">
  <img src="assets/logo.png" width="116" alt="Liqvessa logo">

# Liqvessa

**Liquid Glass for Windows 11**

Глубокая персонализация системного интерфейса · Native Windows appearance customization

![Installer](https://img.shields.io/badge/installer-0.8.51-8957E5?style=flat-square)
[![Source](https://img.shields.io/badge/source-0.8.52-564EA0?style=flat-square)](BUILDING.md)
[![License](https://img.shields.io/badge/license-MIT-187C72?style=flat-square)](LICENSE)
![Windows 11](https://img.shields.io/badge/Windows-11-0078D4?style=flat-square&logo=windows)
![x64](https://img.shields.io/badge/architecture-x64-24292F?style=flat-square)
![Release downloads](https://img.shields.io/github/downloads/vkat5698/Liqvessa/total?style=flat-square&label=release%20downloads)

[![Download Liqvessa](https://img.shields.io/badge/Download-Liqvessa%200.8.51-7856D8?style=for-the-badge&logo=github&logoColor=white)](https://github.com/vkat5698/Liqvessa/releases/download/v0.8.51/Liqvessa-0.8.51-x64-Setup.exe)

[Релизы / Releases](https://github.com/vkat5698/Liqvessa/releases) · [Обратная связь / Issues](https://github.com/vkat5698/Liqvessa/issues) · [Галерея / Gallery](#галерея--gallery) · [Русский](#русский) · [English](#english)

[Исходники / Source](src) · [Сборка и тесты / Build and test](BUILDING.md) · [MIT](LICENSE)

<img src="assets/prism.png" alt="Liqvessa Prism — artwork inspired by the live application background" width="100%">
</div>

---


## Галерея / Gallery

Примеры оформления Windows 11 на основе снимков Liqvessa 0.8.51. Изображения переработаны для презентации: личные данные заменены, фон и отдельные визуальные детали реконструированы для наглядной демонстрации прозрачности. Это иллюстрации по реальным снимкам, а не точные скриншоты или измерения прозрачности.

*Windows 11 styling examples based on Liqvessa 0.8.51 screenshots. Retouched presentation illustrations: personal details are replaced and background/UI details reconstructed to make transparency visible. They are not literal screenshots or measurements of opacity.*

### Проводник / File Explorer

![Liqvessa — File Explorer glass styling, retouched reference](assets/gallery/explorer.png)

Прозрачная системная подложка и цветовая тонировка. / Transparent backdrop and color tint.

### Меню «Пуск» / Start menu

![Liqvessa — Start menu styling, retouched reference](assets/gallery/start.png)

Стеклянный фон с независимым управлением прозрачностью и радиусом. / Glass backdrop with independent transparency and radius settings.

### Контекстное меню / Context menu

![Liqvessa — modern context menu styling, retouched reference](assets/gallery/context-menu.png)

Тонированное оформление современного меню правой кнопки. / Tinted modern right-click menu.

### Панель задач / Taskbar

![Liqvessa — taskbar styling, retouched reference](assets/gallery/taskbar.png)

Прозрачность фона системной панели без изменения её расположения. / Taskbar background transparency without changing its position.

---

# Русский

## Исходники 0.8.52

На этой странице доступен [установщик 0.8.51 для Windows 11](https://github.com/vkat5698/Liqvessa/releases/tag/v0.8.51). Описание релиза и галерея ниже относятся к нему. Из [исходников 0.8.52](BUILDING.md) можно собрать приложение и установщик для Windows x64.

В 0.8.52 есть экспериментальный режим для Windows 10 со сборки 19041. Прозрачность Проводника и классических меню затрагивает также текст и значки. Предел составляет 25% в Clear и 15% в Regular. Для панели задач и «Пуска» используется системная тонировка. Визуальная проверка на реальной Windows 10 и через AnyDesk ещё нужна.

Принимаем изменения через pull request. Укажите версию Windows, затронутую поверхность, способ проверки и результат восстановления исходного оформления. Для сообщений об ошибках уберите из снимков и журналов личные данные.

## Что такое Liqvessa

Liqvessa — приложение для глубокой визуальной персонализации Windows 11, вдохновлённое концепцией Liquid Glass. Оно работает с реальными элементами системной оболочки, а не только с обоями или собственным окном настроек.

Меняйте стеклянный материал, прозрачность, цвет и скругления системных поверхностей, независимо настраивайте Проводник, меню «Пуск», панель задач и современные контекстные меню. Применяйте оформление одним действием или редактируйте каждый поддерживаемый элемент отдельно.

## Возможности версии 0.8.51

| Раздел | Что можно делать |
| --- | --- |
| **Включить всё** | Одним действием применить оформление к поддерживаемым поверхностям. Просматривать общий статус агента, состояние отдельных разделов и отключать оформление полностью. |
| **Материал** | Выбирать Clear / Regular, использовать совместимый системный материал или экспериментальное живое GPU-преломление; настраивать преломление 0–48 px и размытие 0–30 px в оптическом режиме. |
| **Проводник** | Менять оттенок фона (#RRGGBB), прозрачность и скругление. Стекло охватывает поддерживаемые папки, страницу «Главная», область навигации и верхнюю панель с сохранением текста и значков. |
| **Оформление окон** | Настраивать тёмный заголовок и предпочтение штатных углов совместимых окон. Собственный радиус Проводника — 0–60 px. Есть выбор области применения, список исключений по именам EXE и тестовое окно для проверки оформления. |
| **Меню «Пуск»** | Изменять тонировку, прозрачность и скругление фона «Пуска» и его всплывающих меню. Системные пункты и команды питания сохраняются. |
| **Панель задач** | Настраивать фон, тонировку, прозрачность и радиус отдельно от «Пуска», без изменения размера и расположения панели. |
| **Контекстные меню** | Оформлять поддерживаемые современные меню правой кнопки мыши: фон, цвет, прозрачность, радиус. Для просмотра изменений откройте меню ещё раз после применения. |
| **Демонстрация** | Интерактивная сцена Win2D с перетаскиваемой стеклянной панелью, изменяемым преломлением, размытием, бликами, молочным оттенком, радиусом, палитрой и анимацией фона. |
| **Material Lab** | Отдельная GPU-панель для сравнения Clear / Regular и проверки оптических эффектов на тестовой сцене. |
| **Профили** | Шесть встроенных вариантов оформления; сохранение собственных настроек, импорт и экспорт JSON-профилей, визуальный предпросмотр. |
| **Настройки Studio** | Русский и английский языки; светлая, тёмная и системная тема приложения; живой фон Prism с настройкой скорости, интенсивности и автоматическим снижением нагрузки. |
| **Фоновая работа** | Агент продолжает работу после закрытия редактора. Управление через значок рядом с часами, опциональный запуск при входе в Windows. |
| **Восстановление** | Возврат предыдущего активного оформления или отключение и восстановление всех доступных поверхностей, диагностика агента. |

### Два способа отрисовки

- **Совместимый режим** — режим по умолчанию. Системная подложка и тонировка без захвата рабочего стола и без исключения окон из снимков. В этом режиме контекстные меню могут показывать прозрачный фон без размытия, а Clear и Regular используют одну системную подложку.
- **Живой оптический режим** — экспериментальное GPU-преломление содержимого под стеклом. Требует явного подтверждения локальной работы во вкладке «Материал». При удалённом сеансе Windows живой захват отключается; при наличии AnyDesk предусмотрено переключение в совместимый режим.

В режиме живого стекла оформленные окна могут не попадать в снимки и записи экрана. Главное окно Liqvessa остаётся доступным для захвата. Перед записью экрана или удалённым подключением используйте кнопку «Выключить живой режим»; цвет и прозрачность сохранятся. Возобновление живого режима выполняется отдельно.

### Коллекция профилей

Obsidian Gold · Arctic Silver · Amethyst Night · Midnight Tide · Jade Mist · Ember Silk.

Выбор профиля в предпросмотре меняет черновик. Для фактического изменения Windows нажмите «Применить» или «Включить всё».

## Глубина интеграции и ограничения

Liqvessa использует нативные компоненты интеграции с Проводником и оболочкой Windows, DWM для поддерживаемых атрибутов окон и GPU-рендеринг для оптического материала. Поэтому эффекты могут применяться непосредственно к системным элементам, а не имитировать весь рабочий стол отдельным макетом.

- Windows Search пока не оформляется.
- Клиентские области произвольных сторонних приложений не заменяются; цвета рамки, заголовка и текста в редакторе предназначены для тестового окна.
- Произвольный радиус других окон с системной рамкой DWM не реализован.
- Классические контекстные меню и меню приложений остаются штатными.
- Радиус системных поверхностей зависит от их размеров, маски и системной тени. Размер «Пуска» не меняется.
- Поддержка зависит от сборки Windows, драйверов и конкретных окон; высококонтрастные системные режимы имеют приоритет.

Проект развивается. Глубокая интеграция с оболочкой не означает гарантии совместимости с каждой сборкой Windows или всеми сторонними программами.

## Системные требования

| | |
| --- | --- |
| Поддерживаемая ОС | Windows 11 |
| Архитектура | x64 |
| Оптическая GPU-панель | Direct3D 11 (feature level 11.0); совместимый графический драйвер |
| Интерфейс | Русский / English |
| Распространение | EXE-установщик для текущего пользователя |

Установщик включает компоненты среды выполнения приложения. Минимальный объём RAM, гарантированный FPS и универсальные показатели CPU/GPU не заявляются: они зависят от конфигурации и пока не подтверждены тестами для всех устройств. Windows 10 не является поддерживаемой платформой публичного релиза.

## Скачать и начать

1. Скачайте [Liqvessa-0.8.51-x64-Setup.exe](https://github.com/vkat5698/Liqvessa/releases/download/v0.8.51/Liqvessa-0.8.51-x64-Setup.exe).
2. Запустите установщик, выберите язык и при желании включите запуск при входе в Windows.
3. Откройте Liqvessa через меню «Пуск».
4. Начните с совместимого режима и нажмите «Включить всё».
5. Настройте нужные разделы, примените изменения и сохраните профиль.

Все опубликованные версии доступны в [Releases](https://github.com/vkat5698/Liqvessa/releases).

### Проверка файла

Скачайте [SHA256SUMS.txt](https://github.com/vkat5698/Liqvessa/releases/download/v0.8.51/SHA256SUMS.txt) из того же релиза. В PowerShell, открытом в папке скачивания:

```powershell
Get-FileHash .\Liqvessa-0.8.51-x64-Setup.exe -Algorithm SHA256
```

Сравните полученное значение с контрольной суммой в файле. Совпадение подтверждает целостность скачанного файла, но не является цифровой подписью.

### Как отключить или удалить

В разделе «Восстановление» нажмите «Отключить и восстановить всё». Для удаления используйте «Параметры Windows → Приложения → Установленные приложения → Liqvessa → Удалить». Если оболочка удерживает файлы, сохраните свою работу и следуйте сообщению установщика: может потребоваться выход из Windows и повторное удаление.

## Обратная связь

[Сообщить об ошибке или предложить функцию](https://github.com/vkat5698/Liqvessa/issues).

Укажите версию Liqvessa, сборку Windows (winver), видеокарту, режим материала и точные действия для воспроизведения. Приложите снимок или запись, если это возможно. Не публикуйте личные данные и секреты.

---

# English

## Source 0.8.52

The [0.8.51 installer for Windows 11](https://github.com/vkat5698/Liqvessa/releases/tag/v0.8.51) is the release described by the gallery and feature list. You can [build 0.8.52 from source](BUILDING.md), including the x64 installer.

The 0.8.52 source includes an experimental Windows 10 mode for build 19041 and later. Explorer and classic menu transparency affects the entire window, including text and icons. It is capped at 25% in Clear and 15% in Regular. The taskbar and Start use system tinting. Visual testing on Windows 10 and over a real AnyDesk connection is still needed.

Pull requests are welcome. Include the Windows build, affected surface, steps to verify your change and the result of restoring the original appearance. Remove personal data from screenshots and logs before reporting a bug.

## What is Liqvessa?

Liqvessa is a deep visual customization application for Windows 11 inspired by Liquid Glass. It integrates with actual Windows shell surfaces rather than only changing wallpaper or its own settings window.

Adjust glass material, tint, transparency and corner radii; personalize File Explorer, Start, the taskbar and modern context menus independently, or apply everything with one action.

## Features in 0.8.51

| Section | What you can do |
| --- | --- |
| **Enable all** | Apply styling to supported surfaces together, inspect agent and section status, or disable all styling. |
| **Material** | Choose Clear / Regular, compatible system material or experimental live GPU refraction. Optical settings include 0–48 px refraction and 0–30 px blur. |
| **File Explorer** | Adjust backdrop tint (#RRGGBB), transparency and rounding on supported folders, Home, navigation and top bar while preserving text and icons. |
| **Window appearance** | Set dark title bars and native corner preferences for compatible windows. Explorer custom radius: 0–60 px. Select scope, exclude EXE names and open a native preview window. |
| **Start menu** | Adjust tint, transparency and background radius for Start and its flyouts while retaining native items and power commands. |
| **Taskbar** | Change background, tint, transparency and radius independently of Start, without altering the panel's size or position. |
| **Context menus** | Style supported modern right-click menus with tint, transparency and radius. Reopen the menu after applying changes. |
| **Demo** | Interactive Win2D scene with draggable glass, refraction, blur, highlights, milky tint, radius, backdrop palettes and animation. |
| **Material Lab** | Separate GPU test panel for comparing Clear / Regular and optical effects. |
| **Profiles** | Six built-in presets, custom settings, JSON import/export and visual previews. |
| **Studio settings** | Russian and English UI, light/dark/system app themes, and animated Prism background with speed, intensity and automatic workload reduction. |
| **Background agent** | Keep styling active after closing the editor, manage it from the notification area and optionally start it at Windows sign-in. |
| **Recovery** | Restore the previous active styling or disable and restore accessible surfaces; inspect agent diagnostics. |

### Two rendering approaches

- **Compatible mode** — default. System backdrop and tint without desktop capture or screenshot exclusion. Context menus may display transparency without blur, and Clear / Regular share a system backdrop in this mode.
- **Live optical mode** — experimental GPU refraction of content behind glass. It requires explicit local-use confirmation in Material. Live desktop capture is disabled in Windows remote sessions; compatibility switching is provided for AnyDesk.

Live-styled windows may be missing from screenshots and screen recordings. The Liqvessa control window remains capturable. Before recording or connecting remotely, use **Turn off live mode**; tint and transparency remain active. Resume live mode separately.

### Profile collection

Obsidian Gold · Arctic Silver · Amethyst Night · Midnight Tide · Jade Mist · Ember Silk.

Selecting a profile in the preview edits the draft. Choose Apply or Enable all to style Windows.

## Native integration and limitations

Native Explorer and shell integration components, DWM window attributes and GPU rendering allow the application to style actual system surfaces rather than a mock desktop.

- Windows Search is not styled.
- Arbitrary third-party client areas are not replaced. Border, title and title-text color controls are intended for the native preview window.
- Custom radius for other DWM-framed windows is not implemented.
- Classic and application-specific context menus retain native styling.
- Surface size, clipping and shadow can limit visible rounding. Start width is unchanged.
- Coverage depends on the Windows build, drivers and target windows. Windows contrast themes take priority.

Deep integration does not guarantee compatibility with every Windows build or third-party application.

## Requirements

| | |
| --- | --- |
| Supported OS | Windows 11 |
| Architecture | x64 |
| Optical GPU panel | Direct3D 11 feature level 11.0 and compatible graphics driver |
| Interface | Russian / English |
| Distribution | Per-user EXE installer |

Runtime components are included. Minimum RAM, guaranteed FPS and universal CPU/GPU figures have not been established for all devices. Windows 10 is outside the public release's supported scope.

## Download and installation

1. Download [Liqvessa-0.8.51-x64-Setup.exe](https://github.com/vkat5698/Liqvessa/releases/download/v0.8.51/Liqvessa-0.8.51-x64-Setup.exe).
2. Run the installer, choose your language and optionally enable sign-in startup.
3. Open Liqvessa from the Start menu.
4. Start with compatible mode and select Enable all.
5. Customize individual surfaces, apply your changes and save your profile.

Find published versions in [Releases](https://github.com/vkat5698/Liqvessa/releases).

### Integrity verification

Download [SHA256SUMS.txt](https://github.com/vkat5698/Liqvessa/releases/download/v0.8.51/SHA256SUMS.txt). Open PowerShell in your download folder:

```powershell
Get-FileHash .\Liqvessa-0.8.51-x64-Setup.exe -Algorithm SHA256
```

Compare the resulting hash with the checksum file. A match verifies file integrity, not a digital signature.

### Restore or uninstall

In Recovery, select Disable and restore all. To uninstall, use Windows Settings → Apps → Installed apps → Liqvessa → Uninstall. If shell modules still hold files open, follow the uninstaller's instructions; sign-out and another uninstall attempt may be needed.

## Feedback

[Report bugs or request features](https://github.com/vkat5698/Liqvessa/issues).

Include your Liqvessa version, Windows build (winver), GPU, material mode and reproduction steps. Add screenshots or recordings if possible, without exposing personal data or secrets.

---

<div align="center">

**Liqvessa · Windows, through a different lens.**

[Download](https://github.com/vkat5698/Liqvessa/releases) · [Issues](https://github.com/vkat5698/Liqvessa/issues)

</div>
