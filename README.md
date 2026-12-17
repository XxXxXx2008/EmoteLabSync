# EmoteLabSync

在 SAI2 或 Photoshop 中绘制 EmoteLab 自定义贴图，停笔后自动更新透明 PNG。悬浮窗显示 EmoteLab 的角色预览，支持置顶、缩放和重新框选。

**[下载 Windows x64 便携版](https://github.com/XxXxXx2008/EmoteLabSync/releases/latest)** · [SAI2 使用说明](SAI2使用说明.txt) · [Photoshop 使用说明](使用说明.txt)

## 快速开始

需要 Windows x64、.NET Framework 4.8、EmoteLab 和任一支持的绘画软件。本机测试版本为 SAI2 2024.04.10 和 Photoshop 2025。此项目是独立工具，不含绘画软件、模型和贴图。

1. 从 Releases 下载带 `win-x64` 的 ZIP，完整解压到可写目录。SAI2 版运行 `SAI2\SAI2Sync.exe`，PS 版运行 `Photoshop\EmoteLabSync.exe`。两个版本可以独立使用。
2. 在 EmoteLab 加载模型，勾选「使用自定义贴图」和「自动更新」。保持窗口未最小化，可以让绘画软件盖在上面。
3. 在工作台确认模型和目录，双击缩略图。如果 SAI2 版未找到程序，请选择自己的 `sai2.exe`。在「绘制」层画画，等悬浮窗显示已刷新，再切换画布。
4. 如预览位置不对，右键小窗重新框选角色。退出工作台会停止同步。

## 贴图目录

初次运行会从正在运行的 EmoteLab、Windows 安装记录和 Steam 的多个游戏库中查找贴图。找不到时，先在 EmoteLab 启用自定义贴图，再点「刷新」。两个版本分别记住上次的目录和模型。

| 操作 | 效果 |
| --- | --- |
| 选择目录 | 可粘贴路径、点「浏览」或直接拖入文件夹。支持 EmoteLab 安装目录、`Texture Cache`、模型目录、`Custom Textures` 和普通 PNG 目录 |
| 自动识别 | 重新查找本机的 EmoteLab 安装位置 |
| 刷新 | 重新读取当前来源的模型和 PNG |
| 打开目录 | 在资源管理器中打开实际写入的文件夹 |

切换模型或目录时，旧连接会断开。不同路径下的同名贴图使用独立工作稿和备份。工具可以跨盘写入 PNG。**只有 EmoteLab 当前使用的目录能刷新角色预览**，普通目录只会更新文件。

可选配置项包括初次启动的 `EMOTELAB_CACHE`、SAI2 路径 `SAI2_EXE`。日常使用可以直接通过界面设置。

## 保存方式

| 版本 | 如何同步 | 分层稿 |
| --- | --- | --- |
| [SAI2](SAI2使用说明.txt) | 检查前台进程、专用文件路径和修改标记，停笔后触发保存并读取 PSD 合成图 | 自动保存。保留默认 Ctrl+S 快捷键，SAI2 专有功能请另存原生母稿 |
| [Photoshop](使用说明.txt) | 通过 COM 和 ExtendScript 检查历史记录及图层显隐，导出 PNG 副本 | 手动按 Ctrl+S 保存 |

两个版本各自管理分层稿。请勿同时编辑同一张贴图。首次连接以当前 PNG 为底图，保留原画布大小、透明背景和部件位置。工作稿、首次备份和会话备份分别位于程序旁的 `Work`、`Originals` 和 `Backups`。如需恢复，请先退出同步工具，保留当前版本，再复制备份。

## 开发

在仓库根目录使用 Windows PowerShell 或 PowerShell 7。构建脚本使用 .NET Framework 自带的 C# 编译器。下列示例会输出到单独的 `out` 目录。

```powershell
.\build-sai.ps1 -Output .\out\SAI2\SAI2Sync.exe
.\build.ps1 -Output .\out\PS\EmoteLabSync.exe
.\test.ps1
```

两个版本共享选图窗口和 Windows DWM 预览。SAI2 版本读取 8 位 RGB PSD 的合成数据，支持原始及 RLE 压缩。格式参考 [Adobe Photoshop File Formats Specification](https://www.adobe.com/devnet-apps/photoshop/fileformatashtml/)。
