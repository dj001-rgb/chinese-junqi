# 中国军旗（视障无障碍版）

面向视障玩家的 Windows 桌面无障碍中国军旗（陆战棋）游戏，基于 **C# `.NET 8.0-windows` WinForms** 与 **NAudio** 开发。

## 核心特性

- **读屏适配**：优先直连 **争渡读屏（ZDSR）** 开放接口（支持安装版与绿色便携版，低延迟打断扫盘、排队播报战报与防吞字），并兼容 **NVDA** 与 Windows 自带 **讲述人**。
- **纯数字 `(X，Y)` 坐标与快捷跳棋**：
  - 坐标先列（`1~5`）后行（`1~12`），采用简洁纯数字播报（如 `2，1`、`5，6`）。
  - 主键盘数字行 `1~9`、`0`、`-`、`=` 快速定位己方棋子，`Shift + 同键` 定位敌方可见棋子，内置焦距限定底层按键拦截防止读屏数字/符号回显抢音。
- **四种玩法模式**：明棋模式、暗棋模式、翻棋模式（边翻边走）、先翻后战模式（支持一键全翻开战）。
- **电脑对决（推演演示模式）**：蓝红双电脑对弈推演，支持方向键/数字行扫盘、按 `End`（行尾）推演/重放下一步、按 `Home`（行首）即时回退还原棋盘。
- **九关军衔 AI 引擎**：按军衔从低到高提供 `第 1 关：工兵` 至 `第 9 关：司令` 九个难度关卡，高阶关卡使用零堆分配 `FastBoard` 搜索引擎、PVS、置换表、空着裁剪、LMR 与暗棋信念反推。
- **外置 27 项真实采样音效**：位于 `sounds/` 目录，可对照 `sounds/音效清单.md` 自由替换。

## 开发环境要求

- Windows 10 / 11（x64）
- [.NET 8.0 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- Git

## 常用开发命令

```powershell
# 直接运行游戏
dotnet run --project src/JunqiGame/JunqiGame.csproj

# 运行全部单元测试（xUnit）
dotnet test src/Junqi.sln --verbosity normal

# 发布轻量级单文件版（运行机需已安装 .NET 8 Desktop Runtime x64）
dotnet publish src/JunqiGame/JunqiGame.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:DebugType=None -p:DebugSymbols=false

# 发布免环境独立单文件版（内嵌完整 .NET 8 桌面运行时，可直接发给未装环境的朋友）
dotnet publish src/JunqiGame/JunqiGame.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:SatelliteResourceLanguages=zh-Hans -p:DebugType=None -p:DebugSymbols=false
```

## 目录结构

- `src/Junqi.sln`：解决方案入口
- `src/JunqiGame/`：主程序源码
  - `Core/`：棋盘拓扑、战斗裁决、布阵校验、玩法规则、推演控制器与游戏引擎
  - `Ai/`：九关军衔 AI 引擎（`AiPlayer.cs`）
  - `Services/`：读屏路由（ZDSR/NVDA/UIA）、NAudio 音效与自动存档服务
  - `UI/`：无障碍棋盘控件、底层快捷跳棋键盘钩子与主窗体
- `src/JunqiGame.Tests/`：xUnit 规则与 AI 单元测试
- `sounds/`：27 项正式 `.wav` 音效文件及 `音效清单.md`

## 多人协作指南

1. 接受仓库协作者邀请后克隆代码：
   ```powershell
   git clone https://github.com/dj001-rgb/chinese-junqi.git
   cd chinese-junqi
   ```
2. 每次开发新功能或修 Bug 前，先拉取最新 `main` 并新建功能分支：
   ```powershell
   git checkout main
   git pull origin main
   git checkout -b feat/你的功能名
   ```
3. 提交修改并推送分支，运行 `dotnet test src/Junqi.sln` 确认测试全过后再发起 Pull Request 合并到 `main`：
   ```powershell
   git status
   git add -A
   git commit -m "feat: 简述你的改动"
   git push -u origin feat/你的功能名
   ```
4. 本地的 `saves/`、`bin/`、`obj/`、`*.user` 以及根目录下构建出来的 `.exe` / `.zip` 已被 `.gitignore` 排除，无需提交到仓库。
