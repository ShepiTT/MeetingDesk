# 听记 MeetingDesk

Windows 本地会议字幕、录音转写和中文会议纪要。可通过 MCP 读取正在更新的字幕，或把录音交给本机转写。

**[下载 MeetingDesk.exe](https://github.com/ShepiTT/MeetingDesk/releases/latest/download/MeetingDesk.exe)**

## 第一次打开

1. 双击下载的 EXE，点击「首次使用 · 下载语音模型」。下载约 1.19 GB，可暂停、续传，完成后自动核对 SHA-256。
2. 默认保存到 D 盘的 model\Confucius4-R2T2 目录。检测到匹配的旧版模型时可直接使用。没有 D 盘时使用当前用户的本地应用数据目录。
3. 点「运行字幕示例」体验原速识别。开会时选择麦克风或电脑声音，点「开始实时字幕」。已有录音可直接点「导入录音」。

## 总结与 MCP

在「词库与连接 → 从文件夹提取」选择资料目录，即可从通讯录、产品台账、品牌文件等生成词条候选。支持子文件夹，以及 DOCX、XLSX、PPTX、文字型 PDF、CSV、TSV、TXT 和 Markdown。选中一行可查看来源和原文，双击可修改名称或简称，再勾选导入本机词库。重名简称保留核对；扫描图片和扫描版 PDF 暂不支持文字识别。

“会议总结”支持从逐字稿或粘贴的 ima 转写中摘录进展、决定、行动和待确认事项。纪要保留原文位置，可编辑、复制或导出 Markdown。带有来源的公司简称按本机词库处理。

MCP 使用 stdio，启动命令为下载的 EXE 的完整路径，参数为 --mcp。在「词库与连接」可以复制当前路径对应的配置。可调用录音转写、进度查询、取消转写、实时字幕、词库读取、会议总结和状态查询。

## 运行环境

Windows 10/11 x64、.NET Framework 4.8、Windows 媒体组件和支持 Vulkan 的显卡驱动。单文件程序首次打开会将内置运行组件解压到当前用户的本地应用数据目录。模型准备好后即可离线识别。

模型目录可以通过环境变量 MEETINGDESK_MODEL_DIR 指定。首次下载的模型来自固定版本的公开社区量化文件，主站不可用时会尝试镜像。[模型文件与版本](https://huggingface.co/Nairod785/Confucius4-R2T2-Q4_K_M-GGUF/tree/b1ea19256fb77a8d8ab7b091dc75378e15952605)

语音模型基于网易有道 Confucius4-R2T2，推理引擎使用 audio.cpp，音频输入使用 NAudio。[模型项目](https://github.com/netease-youdao/Confucius4-R2T2) · [推理引擎](https://github.com/0xShug0/audio.cpp) · [组件许可](notices/)
