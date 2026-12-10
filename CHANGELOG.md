# FieldSim 改动记录

## v1.5.0 · 2026-12-10 · 批量导入设备和地址表

设备总览新增「批量导入」入口，内置可保存的 Excel 模板。支持同时选择 .xlsx、CSV、TSV 和 FieldSim 设备 XML 备份。四种协议均支持批量创建设备、按设备名补点和按地址组分配公共点位。地址组会随设备保存，后续可直接导入该组的新点位。

预览列出各设备新增和跳过的点数，可检查点位来源。冲突或无效数据会阻止整批写入。保留已有点位运行值，需调整的设备在停止后导入。联调说明包含 Excel 填写步骤和 CSV 示例。

验证了发布包内置模板的 5 台设备、10 个点位，设备总览入口、确认保存、配置重载、旧配置兼容、重复导入、错误行定位、取消操作、GBK 中文、XML 备份及原有监视与报警读写。使用 100 台设备和 100 个公共点位，验证了展开后的 10000 个点位及分组匹配。

[Windows 发布包](releases/FieldSim-v1.5.0-Windows.zip) · SHA-256

562dd01be12566b4610d85d650972792806a20186b4bf6cd1fafcf765051f6f1

## v1.4.0 · 2026-12-08 · Siemens S7 与 OPC DA 模拟设备

经典 S7 支持 ISO-on-TCP 握手、PDU 协商、单项和多项 Read Var / Write Var。可配置 DB、M、I、Q 区的 16 位字与 BOOL 报警，同一字节内的位共享运行时数据。地址错误会记录客户端、存储区、偏移、返回码和请求数据。

OPC DA 为每台设备提供独立 ProgID。客户端可浏览点位和属性、同步或异步读写 UInt16 与 BOOL，并订阅数据变化。支持按需临时注册 OPCEnum 系统目录。联调说明增加了两种协议的 WinCC 连接和地址填写示例。

已用独立 NodeS7 客户端连续完成 20 轮字和位读写。OPC Foundation 32 位 COM 客户端在单独进程中验证了按 ProgID 连接、浏览、属性、同步及异步读写、未知 Item ID 的 HRESULT，以及从 False 到 True 的订阅通知。两个协议的写入值均显示在发布程序的监视页。已回归 Modbus/FINS 报警、地址错误和旧版界面流程。系统目录注册及清理逻辑经过隔离注册表测试；管理员授权后的 OPCEnum 整机发现、现场 WinCC Runtime 和跨机 DCOM 尚待现场验证。

[Windows 发布包](releases/FieldSim-v1.4.0-Windows.zip) · SHA-256

7706a92f319ba9f9db759bfe0b34227918485919c9b3f3b9bca45ceb3c30c931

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
