# FieldSim 工业设备仿真器

FieldSim 是 Windows 桌面设备仿真器，提供 Modbus TCP、FINS/TCP、经典 Siemens S7 和本机 OPC DA。可配置设备与数据点，在「数据监视」读写实时值和 BOOL 报警，在「通信日志」查看地址和协议错误。

解压当前版本后运行 FieldSim.exe。S7 默认使用 TCP 102、机架 0、槽 2。OPC DA 通过每台设备独立的 ProgID 连接，点位名称即 Item ID。

- [下载 v1.4.0 Windows 版](releases/FieldSim-v1.4.0-Windows.zip)
- [WinCC 联调说明和地址示例](联调说明.txt)
- [各版本改动记录](CHANGELOG.md)

在 Windows 上运行 build.cmd 可使用系统的 .NET Framework 编译器重新生成程序。
