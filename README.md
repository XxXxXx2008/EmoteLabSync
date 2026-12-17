# EmoteLabSync

在 SAI2 或 Photoshop 中绘制 EmoteLab 自定义贴图，停笔后自动更新透明 PNG。悬浮窗显示 EmoteLab 的角色预览，支持置顶、缩放和重新框选。

## 快速开始

需要 Windows x64、.NET Framework 4.8、EmoteLab 和任一支持的绘画软件。本机测试版本为 SAI2 2024.04.10 和 Photoshop 2025。此项目是独立工具，不含绘画软件、模型和贴图。

在项目目录中用 PowerShell 编译所需版本。默认输出位置分别为 `D:\EmoteLabSync\SAI2\SAI2Sync.exe` 和 `D:\EmoteLabSync\EmoteLabSync.exe`。如已有同名程序，请先退出，或用 `-Output` 指定不同位置。

```powershell
.\build-sai.ps1
.\build.ps1
```

如果软件安装位置与默认路径不同，可在启动工具前设置以下环境变量。请替换为实际路径，贴图目录应指向各模型文件夹的上一级。

```powershell
$env:EMOTELAB_CACHE = 'D:\STEAM\steamapps\common\EmoteLab\EmoteLab_Data\StreamingAssets\Texture Cache'
$env:SAI2_EXE = 'D:\[Saier]SAI Ver.2\sai2.exe'
& 'D:\EmoteLabSync\SAI2\SAI2Sync.exe'
```

1. 在 EmoteLab 加载角色，勾选「使用自定义贴图」和「自动更新」。保持窗口未最小化。
2. 启动对应工具，双击缩略图打开专用 PSD。在「绘制」层画画，等悬浮窗显示已刷新，再切换画布。
3. 如预览区域不对，右键小窗重新框选。退出工作台会停止同步。

## 保存方式

| 版本 | 如何同步 | 分层稿 |
| --- | --- | --- |
| [SAI2](SAI2使用说明.txt) | 检查前台进程、专用文件路径和修改标记，停笔后触发保存并读取 PSD 合成图 | 自动保存。保留默认 Ctrl+S 快捷键，SAI2 专有功能请另存原生母稿 |
| [Photoshop](使用说明.txt) | 通过 COM 和 ExtendScript 检查历史记录及图层显隐，导出 PNG 副本 | 手动按 Ctrl+S 保存 |

两个版本各自管理分层稿。请勿同时编辑同一张贴图。首次连接以当前 PNG 为底图，保留原画布大小、透明背景和部件位置。工作稿、首次备份和会话备份分别位于程序旁的 `Work`、`Originals` 和 `Backups`。如需恢复，请先退出同步工具，保留当前版本，再复制备份。

## 开发

本地构建示例，不覆盖已安装的程序。

```powershell
.\build-sai.ps1 -Output .\out\SAI2\SAI2Sync.exe
.\build.ps1 -Output .\out\PS\EmoteLabSync.exe
```

两个版本共享选图窗口和 Windows DWM 预览。SAI2 版本读取 8 位 RGB PSD 的合成数据，支持原始及 RLE 压缩。格式参考 [Adobe Photoshop File Formats Specification](https://www.adobe.com/devnet-apps/photoshop/fileformatashtml/)。
