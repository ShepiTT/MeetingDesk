# 听记 MeetingDesk

Windows 本地会议字幕、录音转写和中文会议纪要。可通过 MCP 读取正在更新的字幕，或把录音交给本机转写。

**[下载 MeetingDesk.exe](https://github.com/ShepiTT/MeetingDesk/releases/latest/download/MeetingDesk.exe)**

## 第一次打开

1. 双击 EXE，打开「语音模型」选择和下载模型。
2. 点「运行字幕示例」体验原速识别。开会时选择麦克风或电脑声音，点「开始实时字幕」。已有录音可直接点「导入录音」。

## 选择语音模型

在左下角打开「语音模型」，选择模型后可下载。已下载的模型点「使用此模型」即可切换。程序会记住选择，下一次录音转写和实时字幕使用该模型。正在运行的任务继续使用启动时的模型。

| 模型 | 运行方式 | 中文字幕 | 首次下载 |
| --- | --- | --- | --- |
| 网易有道 Confucius4-R2T2（默认） | Vulkan 显卡 | 边说边更新 | 约 1.19 GB |
| FunAudioLLM SenseVoice Small | CPU | 每积累约 3 秒音频更新，结束时补齐尾段 | 约 254 MB |

模型单独保存在 `D:\model\Confucius4-R2T2` 和 `D:\model\SenseVoice-Small`。没有 D 盘时使用 `%LOCALAPPDATA%\MeetingDesk\models` 下的对应目录。两者都支持离线转写，使用同一份公司词库生成纪要。模型管理器下载固定版本的 GGUF 文件，支持续传和 SHA-256 校验，也能识别已有的匹配版本。

默认模型来自网易有道开源项目，Windows 版使用适配 audio.cpp 的社区量化权重。[网易有道模型](https://github.com/netease-youdao/Confucius4-R2T2) · [R2T2 量化文件](https://huggingface.co/Nairod785/Confucius4-R2T2-Q4_K_M-GGUF/tree/b1ea19256fb77a8d8ab7b091dc75378e15952605) · [SenseVoice Small 量化文件](https://huggingface.co/FunAudioLLM/SenseVoiceSmall-GGUF-audiocpp/tree/5c3fcfe748a8714216bc135476d5863084fddb72)

## 总结与 MCP

在「词库与连接 → 从文件夹提取」选择资料目录，即可从通讯录、产品台账、品牌文件等生成词条候选。支持子文件夹，以及 DOCX、XLSX、PPTX、文字型 PDF、CSV、TSV、TXT 和 Markdown。选中一行可查看来源和原文，双击可修改名称或简称，再勾选导入本机词库。重名简称保留核对；扫描图片和扫描版 PDF 暂不支持文字识别。

“会议总结”支持从逐字稿或粘贴的 ima 转写中摘录进展、决定、行动和待确认事项。纪要保留原文位置，可编辑、复制或导出 Markdown。带有来源的公司简称按本机词库处理。

MCP 使用 stdio，启动命令为下载的 EXE 的完整路径，参数为 --mcp。在「词库与连接」可以复制当前路径对应的配置。用 `list_models` 查看已安装模型，`transcribe_audio` 可通过 `model_id` 为单次录音指定模型。可调用录音转写、进度查询、取消转写、实时字幕、词库读取、会议总结和状态查询。

## 运行环境

Windows 10/11 x64、.NET Framework 4.8 和 Windows 媒体组件。R2T2 需要 Vulkan 显卡驱动。单文件程序首次打开会将内置运行组件解压到当前用户的本地应用数据目录。

已有的 `MEETINGDESK_MODEL_DIR` 设置继续指定 R2T2 的完整目录。设置此变量时，SenseVoice Small 使用该目录的 `SenseVoice-Small` 子目录。音频输入使用 NAudio。[推理引擎](https://github.com/0xShug0/audio.cpp) · [组件许可](notices/)

## 从源码构建

在 Windows x64 上安装 .NET Framework 4.8，从仓库根目录打开 PowerShell，运行下面的命令。

```powershell
.\Build.ps1 -Portable
```

单文件程序生成在 `_build\release\MeetingDesk.exe`。首次构建会下载 audio.cpp v0.9.6 和 NAudio 1.10.0，并核对依赖压缩包的 SHA-256。启动程序后，可在「语音模型」中下载所选模型。

如需生成安装包，请先安装 Inno Setup 6，再运行 `.\Build.ps1 -Package`。安装包会输出到仓库上一级的 `outputs` 目录。
