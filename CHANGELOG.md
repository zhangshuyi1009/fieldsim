# FieldSim 改动记录

## v1.3.0 · 2026-12-08 · WinCC 地址错误诊断

Modbus TCP 和 FINS/TCP 请求失败时，记录客户端与设备端点、协议错误码、可解析的请求字段和原始请求数据。连续地址不完整时显示首个缺失地址。Modbus 站号不匹配时列出实际站号和设备站号；若已配置的地址疑似使用了五位寄存器编号，提示相应的零基偏移。

左侧「查看最近错误」保留最近一次异常。双击通信日志或按 Enter 可查看、复制完整详情。联调说明增加 WinCC V8.1 经典版 Modicon Quantum 地址对照，以及单字读取成功和跨缺失地址失败的例子。

已用本机 TCP 客户端验证正确读数、地址错位、块内缺失、站号不符及 FINS 范围错误，并检查错误详情窗口、原有协议和 BOOL 报警读写。WinCC 画面按西门子手册说明。

[Windows 发布包](releases/FieldSim-v1.3.0-Windows.zip) · SHA-256

9319db7a78ecf21f6e1e08c117889b2932cc007917e4d0007521cddca9d710f7

## v1.2.0 · 2026-12-07 · 可读写的 BOOL 报警点

增加报警点编辑与监视。Modbus 使用线圈，FINS 使用字内位。可在上位机或监视页写入 True 和 False。

保留当时的原始发布包。已验证界面读写、同字相邻位保留、两种协议的 TCP 报文和旧配置读取。

[Windows 发布包](releases/FieldSim-v1.2.0-Windows.zip) · SHA-256 

c6b7bf0602aa367690c2dffd9010d3c410ea8185f5937561b48b55bec892e9ad

## v1.1.0 · 2026-12-07 · 独立设备 IP 与显示缩放

支持选择本机 IPv4 网卡和同网段设备地址，按需申请临时辅助 IP，最后一台设备停止时释放。放大字体并适配系统 DPI。

保留当时的原始发布包。已在 125% 缩放下检查界面，在本机网卡地址验证双协议读写。新地址的冲突、释放流程使用模拟测试。

[Windows 发布包](releases/FieldSim-v1.1.0-Windows.zip) · SHA-256 

8809fae81b1d242e21f84a7605df6d2838abf78533cec960e42f28a0462e7d66

## v1.0.0 · 2026-12-07 · 首版 Windows 仿真器

实现设备管理、点位配置、Modbus TCP 和 FINS/TCP 服务端、本机数据监视和通信日志。

原始发布包已被覆盖。本归档从当次开发记录恢复源码，用原构建脚本重新编译打包。重建版本通过设备增删改、点位保存和 Modbus TCP 双向读写回归。

[Windows 发布包](releases/FieldSim-v1.0.0-Windows-rebuilt.zip) · SHA-256 

fa1a5e47732e552c56a04da7c125fa73aeb05a5b3879d1b7253e148ae7479424
