# VPNDriveMapper

一个轻量的 Windows 托盘工具：当 VPN 可达时自动映射网络共享盘，VPN 断开后自动断开这些映射。

> 仓库不会包含你的个人 VPN IP、盘符或网络共享路径。所有配置都保存在本机用户目录中。

## 功能亮点

- **纯托盘运行**：启动后只显示系统托盘图标，不占用主窗口。
- **IP 检测 VPN**：通过配置一个 VPN 内网可达 IP 判断连接状态。
- **自动映射共享盘**：VPN 连接后自动映射已配置的盘符。
- **自动断开映射**：VPN 断开后在后台断开配置中的映射，避免托盘 UI 卡顿。
- **右键菜单配置**：检测 IP、检测间隔、盘符映射、开机自启动都可在托盘菜单中设置。
- **动态托盘图标**：图标会根据 VPN 状态和映射状态变化。
- **自动发布**：推送到 `main` 后，GitHub Actions 会自动编译并发布 Release。
- **aTrust 按需管理**：自动检测 aTrust，经首次管理员授权安装守护任务；不用时停止 aTrust、EAIO 后台并禁用三项自恢复任务。打开 aTrust 才启动服务，完全退出后自动清理，开机也会生效。
- **GitHub 自动更新**：启动后和每 6 小时检查正式 Release，自动下载并校验 SHA-256、程序版本。托盘点击“重启安装”完成替换，保留原程序备份与用户配置。

## 运行环境

- Windows
- .NET Framework 4.8
- Visual Studio 或 Build Tools for Visual Studio

## 本地构建

```powershell
dotnet build VPNDriveMapper.csproj -c Release
```

构建输出目录：

```text
bin\Release
```

## 使用方式

1. 启动 `VPNDriveMapper.exe`。
2. 在系统托盘中找到程序图标。
3. 右键托盘图标，进入 `VPN 检测设置` 配置检测 IP 和检测间隔。
4. 进入 `盘符映射` 添加需要映射的盘符和网络共享路径。
5. VPN 连通后，程序会自动映射；VPN 断开后，程序会自动断开。

## aTrust 按需管理

首次检测到 `aTrustService` 时，程序会请求 UAC 管理员授权。拒绝授权不会影响盘符映射，可以随时从托盘“aTrust 按需管理”重新启用。未安装 aTrust 时不作系统更改。

- 使用 VPN：托盘 → **aTrust 按需管理 → 启动 aTrust**。也支持打开 aTrust 原客户端，守护会在 15 秒内启动服务。
- 使用完：从 aTrust 托盘菜单**完全退出**，后台会在 15 秒内停止。关闭窗口、最小化或退出 VPNDriveMapper 不代表退出 aTrust。
- 停用管理：取消“闲置时自动禁用 aTrust”，恢复接管前的服务启动类型、厂商计划任务和用户托盘自启设置。

守护脚本与原设置备份安装到 `%ProgramFiles%\VPNDriveMapper`，普通用户仅能读取。`VPNDriveMapper-aTrustGuard` 计划任务以 SYSTEM 身份在开机时运行，不依赖盘符工具常驻；错误写入该目录的 `guard.log`。不把整个盘符程序提升为管理员，避免映射盘出现在错误的登录会话。

仅管理 `aTrustService`、`eaio_service`，以及 `eaio_watchdog_daily`、`Start-aTrustService-In-Login`、`Start-aTrustService-In-Runing` 三项任务；结束进程前检查安装目录，不修改网络驱动。EAIO 可能同时被其他深信服产品使用，启用此功能会在 aTrust 闲置时一并停用 EAIO。软件升级新建的同名任务也会被重新禁用，原始备份不会被覆盖。

如果曾使用独立的 aTrust 启停脚本或其他守护工具，请先用原工具恢复其接管，避免两套守护互相启停。本工具不会删除其他工具的设置。

## 软件更新

“软件更新”子菜单可关闭自动检查、立即检查、重启安装。更新源固定为本仓库的正式 GitHub Release，附件必须命名为 `VPNDriveMapper-v版本号.zip` 并有 GitHub 提供的 SHA-256 digest。草稿、预发布、旧版、校验失败和缺少主程序的包均不会安装。

安装前程序会正常退出并断开自己配置的映射；新程序启动后重新检测并映射。仅替换 `VPNDriveMapper.exe`，不会覆盖 `%AppData%\VPNDriveMapper\config.xml`；旧程序保存为 `VPNDriveMapper.exe.previous`，启动新进程失败时回退。请将便携版放在当前用户有写权限的目录；无写权限时更新会报错并保留原文件。GitHub 不可达时自动检查静默失败，手动检查显示原因。

## 配置位置

配置文件保存在当前 Windows 用户的应用数据目录：

```text
%AppData%\VPNDriveMapper\config.xml
```

删除该文件后再次启动程序，即可恢复为空配置。

## GitHub Actions 发布

仓库包含自动发布 workflow：

- 推送到 `main` 后自动构建 Release。
- 使用 Windows runner 和 MSBuild 编译 `.NET Framework 4.8` 项目。
- Release 附件只包含运行所需文件，不包含 `.pdb` 调试符号文件。

## 隐私说明

请不要把本机生成的配置文件提交到仓库。源码默认不包含任何个人 IP、盘符或共享路径。
