# Windows Caption Translator

一个面向 Windows 11 的实时字幕翻译悬浮窗。程序读取系统“实时字幕”的日语文本，通过兼容 OpenAI Chat Completions 的接口翻译为简体中文，并将译文显示在可置顶、可锁定的悬浮窗中。

> 本项目调用第三方翻译接口时会产生相应的 API 费用。字幕文本会发送到你在设置中指定的服务端，请先确认其隐私政策。

## 功能

- 自动启动并监听 Windows 实时字幕
- 日语字幕翻译为简体中文，并携带最近上下文保持语义连贯
- 可拖动、调色、调字号和鼠标穿透的置顶悬浮窗
- 托盘菜单、翻译历史和字幕控件树诊断
- 全局快捷键：`Ctrl+Alt+Space` 暂停/继续，`Ctrl+Alt+H` 显示/隐藏
- API Key 使用当前 Windows 用户的 DPAPI 加密后保存在本机

## 运行条件

- Windows 11 x64，并可正常使用系统“实时字幕”功能
- 一个兼容 OpenAI `/chat/completions` 的 API 服务及 API Key
- 从源码构建时需要 [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)

项目依赖 Windows UI Automation，并按 `LiveCaptions` 进程及 `CaptionsTextBlock` 控件定位字幕。Windows 更新若改变控件结构，程序可能无法读取字幕；此时可在设置中生成控件树诊断。

## 从源码运行

```powershell
git clone <你的仓库地址>
cd windows-caption-translator
dotnet run --project .\WindowsCaptionTranslator\WindowsCaptionTranslator.csproj
```

首次启动会打开设置窗口：

1. 填写 API Base URL，例如 `https://api.openai.com/v1`。
2. 填写 API Key 和模型名称；默认模型为 `gpt-4o-mini`。
3. 点击“测试连接”，成功后保存。
4. 播放日语音频，等待 Windows 实时字幕和翻译悬浮窗显示内容。

退出本程序时，Windows 实时字幕窗口也会被关闭。

## 构建与发布

编译 Release 版本：

```powershell
dotnet build .\WindowsCaptionTranslator.sln -c Release
```

发布 Windows x64 单文件版本：

```powershell
dotnet publish .\WindowsCaptionTranslator\WindowsCaptionTranslator.csproj -c Release -r win-x64 --self-contained true
```

默认发布目录为：

```text
WindowsCaptionTranslator\bin\Release\net8.0-windows10.0.22621.0\win-x64\publish\
```

## 本地数据与隐私

运行数据保存在 `%LOCALAPPDATA%\WindowsCaptionTranslator\`：

- `settings.json`：界面和 API 地址等设置，不包含 API Key
- `secrets.dat`：使用 Windows DPAPI（当前用户范围）加密的 API Key
- `app.log`：状态和错误类型，不记录字幕原文、译文或 API Key

翻译历史仅保存在内存中，退出程序后清空。控件树诊断可能包含当前字幕文本，分享诊断内容前请先检查。

## 项目结构

```text
WindowsCaptionTranslator/
├── Abstractions/   # 服务接口
├── Interop/        # Windows API 与全局快捷键
├── Models/         # 设置、字幕和翻译数据模型
├── Services/       # 字幕读取、翻译、存储和托盘逻辑
└── Views/          # WPF 窗口与界面代码
```

## 已知限制

- 当前仅面向 Windows x64。
- 当前翻译提示词固定为“日语到简体中文”。
- 字幕读取依赖 Windows 实时字幕的内部 UI Automation 控件结构。
- 仓库目前没有自动化测试；提交前至少应执行 Release 构建和 `dotnet run --project .\WindowsCaptionTranslator\WindowsCaptionTranslator.csproj -- --smoke-test` 启动检查。
