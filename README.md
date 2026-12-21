# 原神客户端工具（非官方）

[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![.NET](https://img.shields.io/badge/.NET-8.0%20Windows-512BD4)](https://dotnet.microsoft.com/download/dotnet/8.0)

面向《原神》PC 客户端的社区小工具：用公开的 Sophon 接口做 **整包下载 / 区服切换 / 版本同步与 MD5 校验**。

> **本项目与 miHoYo / HoYoverse / 原神官方无关，未获授权或背书。**「原神」等为权利人商标，这里仅作说明用途。  
> 商标与游戏资源归其权利人所有。

---

## 免责声明

使用本软件即表示你已阅读并同意：

1. 自行遵守游戏《用户协议》《隐私政策》及所在地法律。
2. 因下载、修改客户端或违反服务条款导致的账号处罚、设备或法律风险，由你自行承担。
3. 不得用于商业倒卖客户端、绕过鉴权或其它侵权行为。
4. 作者不提供、不托管游戏客户端本体；本仓库也不应包含任何游戏资源文件。

首次启动会弹出声明；侧栏标有「非官方」。

---

## 功能概览

| 页面 | 作用 | 说明 |
|------|------|------|
| **下载客户端** | 整包下载到新目录 | 不会改你已有安装；开下前检查磁盘空间；支持断点续传与 MD5 校验 |
| **转服** | 国服 ↔ 国际服 | 版本号不变；首次较慢，之后可走本地缓存 |
| **更新版本** | 升/降到指定版本 | 对照官方目标清单：升级只补文件；降版本才把多余挪进 `.client-diff-backup`；缺的优先从备份还原，否则下载；下完验 MD5 |

### 更新版本（建议理解）

- **升级**（如 7.2 → 7.3）：不删多余文件，只下载缺少或 MD5 不对的文件（接近「只补差」）。
- **降版本**（如 7.3 → 7.2）：多余文件 **Move 进备份区**（不是永久删除），再下载缺少的。
- **校验修复**：白屏急救——按目标版清单重下坏文件，不挪多余。
- **只比对**：只看差多少，不改磁盘。

> 这不是官方启动器的差分补丁链路，而是「同步到目标版完整清单」。

---

## 可下载 / 可同步的版本（国服完整包）

公开 Sophon CDN **当前**仍可查询的版本（共 **28** 个）。下拉里就是这些；**4.1.0 及更早已下架**（接口常返回 not found）。官方随时可能下架，以工具内列表为准。

| 大版本 | 可下载 |
|--------|--------|
| **7.x** | 7.3.0、7.2.0、7.1.0、7.0.0 |
| **6.x** | 6.7.0、6.6.0、6.5.0、6.4.0、6.3.0、6.2.0、6.1.0、6.0.0 |
| **5.x** | 5.8.0、5.7.0、5.6.0、5.5.0、5.4.0、5.3.0、5.2.0、5.1.0、5.0.0 |
| **4.x** | 4.8.0、4.7.0、4.6.0、4.5.0、4.4.0、4.3.0、4.2.0 |

「下载客户端」「更新版本」目标版均使用同一列表。默认下载最新：**7.3.0**。

---

## 环境要求

- Windows 10/11 x64
- [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0)（或 SDK，用于自己编译）
- 足够磁盘空间（整包客户端通常数十 GB 起）

---

## 快速开始

### 玩家：下载现成包

到 [Releases](https://github.com/naitang369/sophon-client-toolkit/releases) 下载 zip，解压后双击 **`ClientDiffDemo.exe`** 即可。  
界面只写「客户端工具（非官方）」；《原神》相关说明仅出现在本文档。发布包为 **自包含单文件**，一般 **不必再装 .NET**。

> 不要去点仓库里的 `bin\` 调试输出——那是给开发者编译用的，可能缺运行时。

### 开发者：自己编译

```powershell
git clone https://github.com/naitang369/sophon-client-toolkit.git
cd sophon-client-toolkit

# 日常调试（需要本机已装 .NET 8 Desktop）
dotnet build -c Release
.\bin\Release\net8.0-windows\win-x64\ClientDiffDemo.exe

# 打给别人用的发布包（推荐）
.\publish.ps1
# 产物：.\publish\win-x64\ClientDiffDemo.exe
```

或一行：

```powershell
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o .\publish\win-x64
```

### 命令行修复（可选）

```text
ClientDiffDemo.exe --repair --game "D:\path\to\client" --to 7.3.0
```

---

## 使用注意

1. 操作前 **完全关闭游戏**。
2. 「下载客户端」目录必须是 **空的新位置**，不要填已有客户端目录。
3. 「更新版本」请选对客户端根目录（含 `YuanShen.exe` 或 `GenshinImpact.exe` 及对应 `*_Data`）。
4. 公开 CDN 可查版本会随官方下架变化；更早版本常返回 not found。
5. 备份目录名为 `.client-diff-backup`，在客户端目录下；升回去时工具会优先尝试从中还原。

---

## 仓库结构

```text
├── README.md / LICENSE / .gitignore / publish.ps1   ← 说明与脚本（根目录）
├── ClientDiffDemo.csproj
├── assets/          ← 图标、背景图
│   ├── icon.ico
│   └── bg.jpg
└── src/             ← 源码
    ├── Program.cs
    ├── DiffEngine.cs
    ├── Sophon.cs
    └── UI/
        ├── MainForm.cs
        ├── MessageDialog.cs
        └── Theme.cs
```

**请勿提交：** `bin/`、`obj/`、`publish/`、`diff-out/`、日志、个人路径、游戏客户端文件。

---

## 技术说明

- UI：WinForms（`net8.0-windows`）
- 清单：Sophon `getGameBranches` / `getBuild` + protobuf 分块清单
- 完整性：按文件 MD5 校验（下载后即验 + 收尾终检）
- 依赖：`Google.Protobuf`、`ZstdSharp.Port`

---

## 参与（提思路 / 改代码）

别人可以这样参与，不需要你单独开通权限（公开库默认即可）：

| 方式 | 适合 | 入口 |
|------|------|------|
| **Discussions** | 只聊思路、建议、用法 | [Discussions](https://github.com/naitang369/sophon-client-toolkit/discussions) |
| **Issues** | 报 Bug、提功能需求 | [Issues](https://github.com/naitang369/sophon-client-toolkit/issues) |
| **Pull Request** | 直接改代码并提交合并请求 | Fork 仓库 → 改完提 PR |

你作为仓库主人可以审核：觉得好的合并，不好的关掉或评论。代码贡献默认按 [MIT](LICENSE) 许可。

---

## 许可证

[MIT](LICENSE)，并附带非官方声明（见 LICENSE 文末）。贡献代码即表示接受相同许可。

---

## 致谢与边界

感谢公开协议与社区讨论带来的实现思路。请把本工具当作 **自用便利脚本**，不要当成官方启动器，也不要做「一键白嫖完整包」类宣传。
