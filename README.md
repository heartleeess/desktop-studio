<div align="center">

# Desktop Studio

**Liquid Glass icons and a customizable dock for Windows 10.**  
**Стеклянные значки и настраиваемый док для Windows 10.**

[![English](https://img.shields.io/badge/Read_in-English-242938?style=flat-square)](#english)
[![Русский](https://img.shields.io/badge/Читать-Русский-242938?style=flat-square)](#русский)

[![Windows 10 x64](https://img.shields.io/badge/Windows_10-x64-2D70CE?style=flat-square)](#requirements)
[![Liquid Glass](https://img.shields.io/badge/Icon_themes-Liquid_Glass-8E50D4?style=flat-square)](#what-you-can-change)
[![Custom dock](https://img.shields.io/badge/Desktop-Custom_dock-167B79?style=flat-square)](#what-you-can-change)

[![Windows releases](https://img.shields.io/badge/Windows_releases-6554E8?style=for-the-badge)](https://github.com/heartleeess/desktop-studio/releases)
[![Build from source](https://img.shields.io/badge/Build_from_source-161B22?style=for-the-badge&logo=github&logoColor=white)](#build-from-source)

</div>

<!--
После добавления docs/screenshots/hero.png раскомментируй этот блок.

<p align="center">
  <img src="docs/screenshots/hero.png" width="100%" alt="Desktop Studio on Windows 10 with Liquid Glass icons and a horizontal dock">
</p>
-->

---

## English

Desktop Studio lets you change how your Windows 10 desktop looks and how you get to your everyday apps. Pick a glass theme for your desktop icons, match the dock to your wallpaper, and put the apps you use most within easy reach.

### What you can change

| Feature | What you can do |
| :--- | :--- |
| **Desktop icon themes** | Style selected shortcuts, folders, and system icons. Try frosted glass, glossy burgundy, black, white, and more. |
| **Glass transparency** | Adjust how much of your wallpaper shows through the background of themed icons. |
| **Icon layout** | Change desktop icon size, hide names, and choose whether Windows shows shortcut arrows. |
| **Custom artwork** | Import your own PNG or ICO artwork and restore the original icons from the app. |
| **Mac-inspired dock** | Place it along the bottom or right edge, choose a theme, and pin your favorite apps. |
| **App and file search** | Open search from the dock and find apps or files by name. |
| **Window controls** | Close a running window from its dock icon. If an app has several windows, you can choose which one to close. |
| **Dock widgets** | Enable the system tray, volume control, and clock individually. |

### Gallery

<!--
После добавления обоих файлов раскомментируй таблицу.

| Desktop icon themes | Dock themes |
| :---: | :---: |
| <img src="docs/screenshots/icon-themes.png" width="420" alt="Desktop shortcuts with coordinated Liquid Glass icon themes"> | <img src="docs/screenshots/dock.png" width="420" alt="Desktop Studio dock themes and layout options"> |
-->

Start with **Frost** for a cool glass finish, **Glossy Burgundy** for a deeper accent, or **Black** and **White** for a monochrome desktop.

### Quick start

1. Open **Desktop Studio** and select the shortcuts you want to style.
2. Choose a theme, adjust the glass transparency, and click **Apply changes**.
3. Pick a dock theme, set its position, and pin your favorite apps.
4. Use the dock to open apps, find files, and close windows.

### Requirements

- Windows 10 x64
- .NET Framework 4.8

### Build from source

Check [GitHub Releases](https://github.com/heartleeess/desktop-studio/releases) for a prebuilt `.exe`. You can also build it locally in PowerShell.

```powershell
git clone https://github.com/heartleeess/desktop-studio.git
cd desktop-studio
.\build.ps1
.\dist\DesktopStudio.exe
```

To build and run the project's smoke tests, use `.\build.ps1 -Smoke`. Test output is saved in `artifacts`.

### Feedback

[Open an issue](https://github.com/heartleeess/desktop-studio/issues/new) to report a bug or suggest a theme. For visual issues, include a screenshot, your Windows version, and the theme you selected. If a shortcut renders incorrectly, mention whether it’s a Steam shortcut, a folder, a regular shortcut, or a system icon.

---

## Русский

Desktop Studio помогает оформить рабочий стол Windows 10 под себя. Подбери стеклянную тему для значков, настрой док под обои и закрепи в нём приложения, которыми пользуешься каждый день.

### Что можно настроить

| Возможность | Что можно сделать |
| :--- | :--- |
| **Темы значков** | Оформи выбранные ярлыки, папки и системные значки. Попробуй матовое стекло, глянцевое бордо, чёрную или белую тему. |
| **Прозрачность стекла** | Настрой, насколько сильно обои просвечивают через подложку значка. |
| **Размер, подписи и стрелки** | Измени размер значков рабочего стола, скрой подписи и настрой отображение стандартных стрелок на ярлыках. |
| **Свои изображения** | Используй PNG или ICO и при необходимости верни оригинальные значки из приложения. |
| **Док в стиле macOS** | Размести панель снизу или справа, выбери тему и закрепи нужные приложения. |
| **Поиск приложений и файлов** | Открой поиск прямо из дока и найди нужное по названию. |
| **Управление окнами** | Закрой окно крестиком на значке приложения. Если окон несколько, выбери нужное из списка. |
| **Виджеты дока** | Включай по отдельности системный трей, регулировку громкости и часы. |

### С чего начать

1. Открой **Desktop Studio** и отметь ярлыки, которые хочешь оформить.
2. Выбери тему, настрой прозрачность и нажми **Применить изменения**.
3. Подбери тему дока, выбери положение и закрепи нужные приложения.
4. Проверь поиск файлов и управление окнами прямо с панели.

Для первого оформления попробуй **Иней**, если хочется холодного матового стекла, или **Бордо глянец**, если нужен насыщенный акцент. Для монохромного оформления есть **Чёрная** и **Белая** темы.

### Как запустить

Понадобятся **Windows 10 x64** и **.NET Framework 4.8**. Готовые сборки можно искать в [GitHub Releases](https://github.com/heartleeess/desktop-studio/releases). Чтобы собрать приложение самостоятельно, выполни в PowerShell команды из раздела [Build from source](#build-from-source).

### Обратная связь

Если ярлык выглядит неправильно или хочется предложить новую тему, [напиши в Issues](https://github.com/heartleeess/desktop-studio/issues/new). Приложи скриншот, укажи версию Windows и название темы. Для проблем со значками также укажи тип элемента — ярлык Steam, папка, обычный ярлык или системный значок.
