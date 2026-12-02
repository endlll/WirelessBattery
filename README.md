# 无线设备电量

Windows 11 x64 任务栏电量应用。当前适配达尔优 A950 Air、PMO P75 和西伯利亚 DM02。其他型号需要单独验证电量读取能力。

从项目的 GitHub Releases 页面下载 `WirelessBattery-<版本>-win-x64.zip`，完整解压后双击 `WirelessBattery.exe`。压缩包自带 .NET 运行时。

电量条自动贴在主任务栏系统图标左侧，显示设备图标、品牌、百分比和进度条。悬停查看型号和连接方式，左键打开设备面板，右键可以刷新或退出。`—` 表示当前没有可用电量，最近一次成功读取时间会显示在面板中。

电量条只显示应用确认已连接的设备，断开后自动移除对应图标。鼠标使用 2.4G 时，即使接收器仍插着，也要收到鼠标的连接回应才会显示。电量条随任务栏位置、显示缩放和可用宽度调整。没有设备连接、任务栏收起、全屏应用盖住任务栏，或空白区不足时，托盘会保留一个应用入口。

## 构建和诊断

有 .NET 10 SDK 时运行下面的命令。也可使用工作区内的 `.dotnet\dotnet.exe`。

```powershell
dotnet publish -c Release -r win-x64 --self-contained -o publish
```

发布目录自带 .NET 运行时。移动应用时请保留 `publish` 目录中的文件。

在本机用户桌面运行诊断会生成三台设备的状态、电量来源和可访问的 HID 接口信息。退出码 `0` 表示三台均取得当前电量，`2` 表示至少一台缺少当前电量。

```powershell
$report = Join-Path (Get-Location) 'diagnostics.json'
$app = Start-Process .\publish\WirelessBattery.exe -ArgumentList '--diagnose', ('"' + $report + '"') -Wait -PassThru
Get-Content $report -Raw
```

PMO 2.4G 共用接收器通过握手回报的键盘硬件 ID 识别 P75。达尔优 2.4G 先确认鼠标与接收器的连接，再查询电池。DM02 已断连时，诊断中的 Windows HFP 缓存只用于排查。应用不会把它显示为当前电量。

协议资料来自 [PMO Hub](https://pmohub.cn/)、[BatteryHub 的 PMO Hub 协议说明](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/main/src/drivers/via_dongle.rs) 和 [BatteryHub 的 CompX 报文说明](https://github.com/ferloom/Wireless-Device-Battery-Monitor/blob/main/src/drivers/compx.rs)。
