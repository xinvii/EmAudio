# EmAudio

A Windows audio management app.

任务栏托盘里的声音设备切换程序：点一下托盘图标打开面板，再点一下就切换设备。适用于 Windows 11，不用安装。

- `EmAudio.exe`：可以直接运行的程序，在 [Releases](https://github.com/xinvii/EmAudio/releases) 页面下载。
- `src`：源代码（C#，.NET Framework 4.8，WPF）。图标是 `src\EmAudio.ico`。
- `icon`：从 Figma 导出的暗色和亮色大图（`small-` 开头的线条更粗，用于小尺寸）、亮色图标 `EmAudio-light.ico`，和生成 ico 的脚本 `make_ico.py`（需要 Python 和 Pillow）。`EmAudio-2048.png` 是之前的 EMA 图标，程序已不再使用。`tray` 里是托盘图标的大图，深色任务栏用白色，浅色任务栏用绿色。
- `tests`：界面测试，用模拟的声音设备，不会改动电脑的设置。

## 重新生成程序

装好 .NET SDK 后，在本文件夹运行：

    dotnet build src -c Release

生成的程序在 `src\bin\Release\net48\EmAudio.exe`。

## 关于页面的 GitHub 地址

“GitHub”“反馈”和“检查更新”使用 `src\Updates.cs` 里的 `Repository`，格式是 `用户名/仓库名`。检查更新会读取这个仓库最新的 Release，标签要写成 `v0.9.0` 这样的版本号。

## 设置保存在哪里

- 常用设备和隐藏的设备：`%APPDATA%\EmAudio\settings.txt`
- 开机自动启动：注册表 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` 里的 `EmAudio`

程序以前叫 QuickAudio。第一次运行 EmAudio 时会沿用旧的设置和开机启动。

图标来自 Figma 设计稿和 Fluent UI System Icons（微软，MIT 许可）。

源代码按 GPL-3.0 许可发布，见 `LICENSE`。
