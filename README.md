# CH270Monitor

Windows x64 下的九州风神 CH270 DIGITAL 数显后台程序。通过 LibreHardwareMonitorLib 采集 CPU 和主板数据，再向 USB HID 设备发送 64 字节报告。显示 CPU 温度、功耗和占用率，末位可显示频率、风扇转速或定时轮换。

程序在 Windows 系统托盘运行，没有主窗口。它不调节风扇，也不安装服务、驱动或启动项。

## 构建

使用 Windows x64、.NET Framework 4.7.2 或更高版本和 Python 3.8 以上版本。在仓库根目录运行

```powershell
.\Build.cmd
```

脚本使用系统自带的 .NET Framework MSBuild。首次构建需要访问 NuGet，后续构建复用 `.packages` 中通过 SHA-256 校验的 DLL。依赖清单见 [scripts/dependencies.lock](scripts/dependencies.lock)。构建不需要管理员权限。

运行文件位于 `bin\Release\`。部署时复制整个目录到可信、可写的位置，保留配置、DLL 和许可证。Python 仅用于构建。

## 使用

1. 确认已安装并启用 [PawnIO](https://pawnio.eu/)。程序启动时会请求管理员权限以读取硬件传感器。
2. 从托盘退出 DeepCool，双击 `bin\Release\CH270Monitor.exe`。检测到原厂客户端时程序会暂停发送，待其退出后自动恢复。如依赖原厂客户端控制散热，请先确认风扇控制方案。
3. 右键单击任务栏通知区域的 **CH270Monitor** 图标。若未看到图标，展开隐藏的图标列表。
   - **打开所在目录** 会在文件资源管理器中打开当前 EXE 所在的目录，可直接查看 `config.json` 和 `monitor.log`。
   - **退出** 会停止采集和数显刷新，释放设备并移除托盘图标。停止刷新后，实测屏幕约 7 秒自动熄灭。

仍可双击同目录的 `Stop.cmd` 或运行 `CH270Monitor.exe --stop` 退出。非交互式会话中程序仅在后台运行。

## 配置

[默认配置](src/CH270Monitor/config.json)在首次构建时复制到输出目录。修改 **运行目录中的 config.json** 后重启程序。重复构建保留现有运行配置，六个字段均需保留。

| 字段 | 默认值 | 可选值 |
| --- | --- | --- |
| `mode` | `alternate` | `alternate` 轮换、`frequency` 固定频率、`fan` 固定转速 |
| `frequencySeconds` | 5 | 频率显示时长，2–3600 秒 |
| `fanSeconds` | 5 | 转速显示时长，2–3600 秒 |
| `refreshMs` | 1000 | 500–2000 毫秒，即使读数不变也会重新发送 |
| `clock` | `average` | `average` 常规核心平均频率、`effective` 平均有效频率 |
| `fan` | `CPU Fan` | `CPU Fan`、`CPU Optional Fan`、`System Fan #1`、`System Fan #2`、`System Fan #3`、`System Fan #4 / Pump` |

## 运行诊断

同目录的 `monitor.log` 记录启动、前 20 次发送、状态变化和错误。超过约 512 KiB 后轮换，保留一份旧日志。

- **屏幕未亮**　检查管理员权限、PawnIO、USB 连接和是否有其他程序在写屏。仅匹配 CH270-DIGITAL（VID 3633、PID 0016、Usage Page FF、Usage 01、输出报告 64 字节）。
- **频率或转速缺失**　程序会回退到可读的另一项。有效的 0 RPM 会保留。若公共读数无效或两个末位通道均不可用，程序暂停发送并尝试重新打开传感器。
- **设备断开**　写入失败后程序会重试。发生超过 8 秒的调度间隔时重新初始化设备和采样。

## 源码与依赖

- [项目文件](src/CH270Monitor/CH270Monitor.csproj)及程序源码位于 `src/CH270Monitor/`。Monitor.cs 负责后台循环和进程协调，Sensors.cs 负责采集，Core.cs 负责配置和协议编码，Display.cs 负责 HID 通信。
- [LibreHardwareMonitorLib 0.9.6](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/tree/v0.9.6) 提供传感器读数。已在 Ryzen 7 9700X、B650M AORUS PRO AX 和 PawnIO 2.2.0 上验证。其他平台的传感器名称可能不同。
- 参考 [CH 系列第二代协议表](https://github.com/Nortank12/deepcool-digital-linux/blob/main/device-list/tables/ch-series-gen2.md)。第三方依赖及许可见 [licenses](licenses/)。
