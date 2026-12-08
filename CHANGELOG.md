# FieldSim 改动记录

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
