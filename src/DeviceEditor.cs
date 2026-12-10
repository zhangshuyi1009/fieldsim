using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Net;
using System.Windows.Forms;

namespace FieldSim
{
    internal sealed class DeviceEditor : Form
    {
        private const string Modbus = "Modbus TCP";
        private const string Fins = "FINS/TCP";
        private const string Normal = "普通点";
        private const string Alarm = "报警 BOOL";
        private static readonly Color Ink = Color.FromArgb(33, 51, 61);
        private static readonly Color Muted = Color.FromArgb(62, 82, 91);
        private static readonly Color Accent = Color.FromArgb(8, 127, 117);
        private static readonly Color Surface = Color.FromArgb(244, 247, 248);
        private static readonly Color Line = Color.FromArgb(217, 227, 229);

        private readonly TextBox deviceName = new TextBox();
        private readonly ComboBox protocol = new ComboBox();
        private readonly ComboBox adapter = new ComboBox();
        private readonly ComboBox ip = new ComboBox();
        private readonly NumericUpDown port = new NumericUpDown();
        private readonly NumericUpDown station = new NumericUpDown();
        private readonly TextBox progIdBox = new TextBox { ReadOnly=true };
        private readonly CheckBox publishOpc = new CheckBox { Text="允许 OPCEnum 浏览（启动时授权）", AutoSize=true };
        private readonly Label adapterLabel = new Label(), ipLabel = new Label();
        private readonly Label stationLabel = new Label();
        private readonly Label addressHint = new Label();
        private readonly Label networkHint = new Label();
        private readonly List<LanNetwork> networks = LanNetwork.All();
        private readonly List<IPAddress> configuredAddresses = new List<IPAddress>();
        private readonly DeviceConfig initialConfig;
        private readonly object offlineEntry = "原网卡离线（保留已配置地址）";
        private readonly Label error = new Label();
        private readonly DataGridView grid = new DataGridView();
        private readonly DataGridViewComboBoxColumn areaColumn = new DataGridViewComboBoxColumn();
        private readonly Dictionary<string, ProtocolDraft> drafts = new Dictionary<string, ProtocolDraft>();
        private readonly string id;
        private string activeProtocol;

        // Keep unfinished entries exactly as typed when toggling the protocol.
        private sealed class ProtocolDraft
        {
            public int Port;
            public int Station;
            public readonly List<string[]> Rows = new List<string[]>();
        }

        public DeviceConfig Result { get; private set; }

        public DeviceEditor(DeviceConfig initial) : this(initial, new DeviceConfig[0]) { }

        public DeviceEditor(DeviceConfig initial, IEnumerable<DeviceConfig> configured)
        {
            SuspendLayout();
            foreach(var config in configured)
            {
                IPAddress address;
                if((initial==null || config.Id!=initial.Id) && IPAddress.TryParse(config.BindIP,out address)) configuredAddresses.Add(address);
            }
            initialConfig = initial;
            id = initial != null && !String.IsNullOrWhiteSpace(initial.Id)
                ? initial.Id : Guid.NewGuid().ToString("N");
            Text = initial == null ? "添加设备" : "设备配置";
            Font = new Font("Microsoft YaHei UI", 10.5f);
            ForeColor = Ink;
            BackColor = Surface;
            AutoScaleDimensions = new SizeF(96f, 96f);
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterParent;
            ShowInTaskbar = false;
            ShowIcon = false;
            MinimizeBox = false;
            MinimumSize = new Size(630, 460);
            ClientSize = new Size(840, 648);

            TableLayoutPanel layout = Table(1);
            layout.Padding = new Padding(20, 8, 20, 8);
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 51));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 223));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 12));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 56));
            Panel viewport = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
            layout.Dock = DockStyle.None;
            layout.Size = ClientSize;
            viewport.Controls.Add(layout);
            Controls.Add(viewport);
            Label heading = Caption(Text, 18f, true);
            layout.Controls.Add(heading, 0, 0);
            layout.Controls.Add(BuildNetworkPanel(), 0, 1);
            layout.Controls.Add(BuildPointsPanel(), 0, 3);
            layout.Controls.Add(BuildFooter(), 0, 4);

            string current = initial == null ? Modbus : initial.Protocol;
            deviceName.Text = initial == null ? "仿真设备" : initial.Name;
            publishOpc.Checked = initial != null && initial.OpcCatalogEnabled;
            progIdBox.Text = OpcDevice.ProgId(id);
            PopulateAdapters(initial);
            ip.TextChanged += delegate { error.Text = String.Empty; };
            if (initial != null)
            {
                ProtocolDraft existing = DefaultDraft(current);
                existing.Port = initial.Port > 0 && initial.Port <= 65535 ? initial.Port : existing.Port;
                existing.Station = current == Modbus ? initial.UnitId : current == S7Memory.Protocol ? initial.S7Slot : initial.FinsNode;
                existing.Rows.Clear();
                if (initial.Points != null)
                    foreach (PointConfig point in initial.Points)
                        existing.Rows.Add(new[] { point.Name, current == S7Memory.Protocol && S7Memory.IsDB(point.Area) ? "DB" : point.Area,
                            current == S7Memory.Protocol ? S7Memory.Address(point) : AddressText(point.Address, point.Bit, point.IsAlarm && current == Fins),
                            point.IsAlarm ? (point.Value != 0).ToString() : point.Value.ToString(CultureInfo.InvariantCulture),
                            point.IsAlarm ? Alarm : Normal });
                drafts[current] = existing;
            }
            protocol.SelectedIndexChanged += delegate { ChangeProtocol(); };
            protocol.SelectedItem = current;
            Load += delegate
            {
                float scale;
                using (Graphics g = CreateGraphics()) scale = g.DpiX / 96f;
                Rectangle desktop = Screen.FromControl(Owner ?? this).WorkingArea;
                Size available = new Size(Math.Max(1, desktop.Width - 8), Math.Max(1, desktop.Height - 8));
                MinimumSize = new Size(Math.Min(MinimumSize.Width, available.Width), Math.Min(MinimumSize.Height, available.Height));
                Size = new Size(Math.Min(Width, available.Width), Math.Min(Height, available.Height));
                Size contentMin = new Size((int)Math.Ceiling(616 * scale), (int)Math.Ceiling(530 * scale));
                viewport.AutoScrollMinSize = contentMin;
                Action fit = delegate
                {
                    layout.Size = new Size(Math.Max(contentMin.Width, viewport.ClientSize.Width),
                        Math.Max(contentMin.Height, viewport.ClientSize.Height));
                };
                viewport.ClientSizeChanged += delegate { fit(); };
                fit();
                grid.ColumnHeadersHeight = (int)Math.Ceiling(35 * scale);
                grid.RowTemplate.Height = (int)Math.Ceiling(34 * scale);
                foreach (DataGridViewRow row in grid.Rows) row.Height = grid.RowTemplate.Height;
            };
            Shown += delegate { deviceName.Select(); deviceName.SelectAll(); };
            ResumeLayout(true);
        }

        private static TableLayoutPanel Table(params float[] widths)
        {
            TableLayoutPanel table = new TableLayoutPanel();
            table.Dock = DockStyle.Fill;
            table.Margin = Padding.Empty;
            table.ColumnCount = widths.Length;
            foreach (float width in widths)
                table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, width));
            return table;
        }

        private Label Caption(string text, float size, bool bold)
        {
            Label label = new Label();
            label.Text = text;
            label.Font = new Font(Font.FontFamily, size, bold ? FontStyle.Bold : FontStyle.Regular);
            label.TextAlign = ContentAlignment.MiddleLeft;
            label.Dock = DockStyle.Fill;
            label.Margin = Padding.Empty;
            return label;
        }

        private static void AddField(TableLayoutPanel parent, int column, int row, int span,
            string title, Control input, Label caption)
        {
            caption.Text = title;
            caption.ForeColor = Muted;
            caption.Margin = Padding.Empty;
            caption.TextAlign = ContentAlignment.BottomLeft;
            caption.Dock = DockStyle.Fill;
            parent.Controls.Add(caption, column, row);
            parent.SetColumnSpan(caption, span);
            input.Dock = DockStyle.Top;
            input.Margin = new Padding(0, 3, column + span == parent.ColumnCount ? 0 : 15, 0);
            parent.Controls.Add(input, column, row + 1);
            parent.SetColumnSpan(input, span);
        }

        private Control BuildNetworkPanel()
        {
            TableLayoutPanel panel = Table(50, 50);
            panel.BackColor = Color.White;
            panel.Padding = new Padding(14, 8, 14, 7);
            foreach (int height in new[] { 23, 34, 23, 34, 23, 34 })
                panel.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            protocol.DropDownStyle = ComboBoxStyle.DropDownList;
            protocol.Items.AddRange(new object[] { Modbus, Fins, S7Memory.Protocol, OpcDevice.Protocol });
            deviceName.MaxLength = 80;
            port.Minimum = 1;
            port.Maximum = 65535;
            station.Minimum = 1;
            station.Maximum = 254;
            ip.DropDownStyle = ComboBoxStyle.DropDown;
            adapter.DropDownStyle = ComboBoxStyle.DropDownList;
            AddField(panel, 0, 0, 1, "设备名称", deviceName, new Label());
            AddField(panel, 1, 0, 1, "通信协议", protocol, new Label());
            AddField(panel, 0, 2, 1, "网络适配器", adapter, adapterLabel);
            AddField(panel, 1, 2, 1, "设备 IP（可输入）", ip, ipLabel);
            AddField(panel, 0, 4, 1, "TCP 端口", port, new Label());
            AddField(panel, 1, 4, 1, "站号", station, stationLabel);
            // Alternate controls use the adapter/IP fields' cells for a COM device.
            progIdBox.Dock=DockStyle.Top; progIdBox.Margin=adapter.Margin;
            publishOpc.Dock=DockStyle.Top; publishOpc.Margin=ip.Margin;
            networkHint.ForeColor = Muted;
            networkHint.Font = new Font(Font.FontFamily, 9.5f);
            networkHint.Dock = DockStyle.Fill;
            networkHint.TextAlign = ContentAlignment.MiddleLeft;
            networkHint.Margin = Padding.Empty;
            panel.Controls.Add(networkHint, 0, 6);
            panel.SetColumnSpan(networkHint, 2);
            return panel;
        }

        private void PopulateAdapters(DeviceConfig initial)
        {
            adapter.Items.Add("手动（本机地址或全部网卡）");
            foreach (LanNetwork network in networks) adapter.Items.Add(network);
            IPAddress original;
            IPAddress.TryParse(initial == null ? null : initial.BindIP, out original);
            LanNetwork match = null;
            foreach (LanNetwork network in networks)
            {
                if (initial == null) { match = network; break; }
                if (!String.IsNullOrEmpty(initial.AdapterId) && network.Id != initial.AdapterId) continue;
                if (original == null || original.Equals(IPAddress.Any) || IPAddress.IsLoopback(original)) continue;
                if (network.Address.Equals(original)) { match = network; break; }
                if (network.Contains(original) && (match == null || network.Prefix > match.Prefix)) match = network;
            }
            if (match != null) adapter.SelectedItem = match;
            else if (initial != null && !String.IsNullOrEmpty(initial.AdapterId))
                adapter.SelectedIndex = adapter.Items.Add(offlineEntry);
            else adapter.SelectedIndex = 0;
            string originalText = initial == null ? null : initial.BindIP;
            SetAddressChoices(originalText, true);
            adapter.SelectedIndexChanged += delegate { SetAddressChoices(ip.Text, false); };
            adapter.DropDown += delegate
            {
                int needed = adapter.Width;
                foreach (object item in adapter.Items)
                    needed = Math.Max(needed, TextRenderer.MeasureText(item.ToString(), adapter.Font).Width + 24);
                adapter.DropDownWidth = Math.Min(needed, Screen.FromControl(adapter).WorkingArea.Width);
            };
        }

        private void SetAddressChoices(string previous, bool opening)
        {
            ip.Items.Clear();
            LanNetwork selected = adapter.SelectedItem as LanNetwork;
            IPAddress address;
            IPAddress.TryParse(previous, out address);
            string next = previous;
            if (selected != null)
            {
                ip.Items.Add(selected.Address.ToString());
                string suggestion = selected.Suggest(configuredAddresses);
                if (!String.IsNullOrEmpty(suggestion) && !ip.Items.Contains(suggestion)) ip.Items.Add(suggestion);
                if (!opening && (address == null || !selected.Usable(address))) next = null;
                if (String.IsNullOrEmpty(next)) next = String.IsNullOrEmpty(suggestion) ? selected.Address.ToString() : suggestion;
                networkHint.Text = "请确认设备 IP 在局域网中空闲。启动时，添加临时地址需要 Windows 管理员授权。";
            }
            else if (ReferenceEquals(adapter.SelectedItem, offlineEntry))
            {
                next = initialConfig.BindIP;
                ip.Items.Add(next);
                networkHint.Text = "原网卡或地址段当前不可用。可保留原设备 IP，或选择在线网卡后更换地址。";
            }
            else
            {
                ip.Items.Add("127.0.0.1");
                ip.Items.Add("0.0.0.0");
                foreach (LanNetwork network in networks)
                    if (!ip.Items.Contains(network.Address.ToString())) ip.Items.Add(network.Address.ToString());
                if (String.IsNullOrEmpty(next) || (!opening && !IsManualAddress(address))) next = "127.0.0.1";
                networkHint.Text = "127.0.0.1 用于本机测试，0.0.0.0 监听全部网卡。要使用同网段新 IP，请选择具体网卡。";
            }
            ip.Text = next;
            error.Text = String.Empty;
        }

        private bool IsManualAddress(IPAddress address)
        {
            return address != null && (address.Equals(IPAddress.Any) || IPAddress.IsLoopback(address)
                || networks.Exists(n => n.Address.Equals(address)));
        }

        private bool ValidateBinding(IPAddress address)
        {
            LanNetwork selected = adapter.SelectedItem as LanNetwork;
            if (selected != null)
            {
                if (!selected.Contains(address) || !selected.Usable(address))
                    error.Text = "请填写所选网卡同网段内可用的主机地址。";
                else if (networks.Exists(n => n.Id != selected.Id && n.Address.Equals(address)))
                    error.Text = "此 IP 已绑定到其他网卡，请选择对应网卡。";
                else return true;
            }
            else if (ReferenceEquals(adapter.SelectedItem, offlineEntry))
            {
                if (address.ToString() == initialConfig.BindIP) return true;
                error.Text = "更改设备 IP 前，请先选择在线网卡。";
            }
            else
            {
                if (IsManualAddress(address)) return true;
                error.Text = "要使用同网段新 IP，请先选择对应网卡。";
            }
            ip.Focus();
            return false;
        }

        private static Button ButtonFor(string text, bool primary)
        {
            Button button = new Button();
            button.Text = text;
            button.FlatStyle = FlatStyle.Flat;
            button.FlatAppearance.BorderColor = primary ? Accent : Line;
            button.ForeColor = primary ? Color.White : Ink;
            button.BackColor = primary ? Accent : Color.White;
            button.Cursor = Cursors.Hand;
            button.Size = new Size(86, 30);
            button.Margin = new Padding(7, 0, 0, 0);
            return button;
        }

        private Control BuildPointsPanel()
        {
            TableLayoutPanel panel = Table(100);
            panel.BackColor = Color.White;
            panel.Padding = new Padding(14, 8, 14, 4);
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 41));
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            panel.RowStyles.Add(new RowStyle(SizeType.Absolute, 37));
            Panel toolbar = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
            Label heading = Caption("数据地址", 12f, true);
            FlowLayoutPanel actions = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 302,
                Padding = new Padding(0, 4, 0, 0), WrapContents = false };
            Button add = ButtonFor("添加点位", false);
            Button alarm = ButtonFor("添加报警点", false);
            alarm.Width = 103;
            Button remove = ButtonFor("删除点位", false);
            actions.Controls.Add(add);
            actions.Controls.Add(alarm);
            actions.Controls.Add(remove);
            toolbar.Controls.Add(heading);
            toolbar.Controls.Add(actions);
            panel.Controls.Add(toolbar, 0, 0);
            grid.Dock = DockStyle.Fill;
            grid.Margin = Padding.Empty;
            grid.BackgroundColor = Color.White;
            grid.BorderStyle = BorderStyle.None;
            grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
            grid.GridColor = Line;
            grid.AllowUserToAddRows = false;
            grid.AllowUserToDeleteRows = false;
            grid.AllowUserToResizeRows = false;
            grid.MultiSelect = false;
            grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
            grid.EditMode = DataGridViewEditMode.EditOnEnter;
            grid.RowHeadersVisible = false;
            grid.EnableHeadersVisualStyles = false;
            grid.Font = Font;
            grid.DefaultCellStyle.Font = Font;
            grid.ColumnHeadersDefaultCellStyle.Font = new Font(Font.FontFamily, 10f, FontStyle.Bold);
            grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
            grid.ColumnHeadersDefaultCellStyle.BackColor = Surface;
            grid.ColumnHeadersDefaultCellStyle.ForeColor = Muted;
            grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = Surface;
            grid.ColumnHeadersDefaultCellStyle.Padding = new Padding(5, 0, 0, 0);
            grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
            grid.ColumnHeadersHeight = 35;
            grid.DefaultCellStyle.SelectionBackColor = Color.FromArgb(225, 243, 240);
            grid.DefaultCellStyle.SelectionForeColor = Ink;
            grid.DefaultCellStyle.Padding = new Padding(5, 0, 0, 0);
            grid.RowTemplate.Height = 34;
            grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
            areaColumn.DisplayStyle = DataGridViewComboBoxDisplayStyle.DropDownButton;
            areaColumn.FlatStyle = FlatStyle.Flat;
            areaColumn.DisplayMember = "Value";
            areaColumn.ValueMember = "Key";
            AddColumn(new DataGridViewTextBoxColumn(), "点位名称", 26);
            AddColumn(areaColumn, "存储区", 28);
            AddColumn(new DataGridViewTextBoxColumn(), "地址", 15);
            AddColumn(new DataGridViewTextBoxColumn(), "初始值", 13);
            var type = new DataGridViewComboBoxColumn { FlatStyle = FlatStyle.Flat };
            type.Items.AddRange(Normal, Alarm);
            AddColumn(type, "点位类型", 18);
            type.DisplayIndex = 1;
            grid.CurrentCellDirtyStateChanged += delegate
            {
                if (grid.IsCurrentCellDirty && grid.CurrentCell is DataGridViewComboBoxCell)
                    grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
            };
            grid.CellValueChanged += delegate(object sender, DataGridViewCellEventArgs e)
            {
                if (e.ColumnIndex == 4 && e.RowIndex >= 0) ConfigureRow(grid.Rows[e.RowIndex]);
            };
            add.Click += delegate { AddPoint(false); };
            alarm.Click += delegate { AddPoint(true); };
            remove.Click += delegate
            {
                if (grid.CurrentRow != null)
                {
                    int index = grid.CurrentRow.Index;
                    grid.CancelEdit();
                    grid.Rows.RemoveAt(index);
                }
            };
            grid.SelectionChanged += delegate { remove.Enabled = grid.CurrentRow != null; };
            panel.Controls.Add(grid, 0, 1);
            addressHint.Dock = DockStyle.Fill;
            addressHint.ForeColor = Muted;
            addressHint.Font = new Font(Font.FontFamily, 9.5f);
            addressHint.TextAlign = ContentAlignment.MiddleLeft;
            addressHint.Margin = Padding.Empty;
            panel.Controls.Add(addressHint, 0, 2);
            return panel;
        }

        private void AddColumn(DataGridViewColumn column, string title, float weight)
        {
            column.HeaderText = title;
            column.FillWeight = weight;
            column.SortMode = DataGridViewColumnSortMode.NotSortable;
            grid.Columns.Add(column);
        }

        private Control BuildFooter()
        {
            TableLayoutPanel panel = Table(100, 0, 0);
            panel.RowCount = 1;
            panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            panel.ColumnStyles[1] = new ColumnStyle(SizeType.Absolute, 96);
            panel.ColumnStyles[2] = new ColumnStyle(SizeType.Absolute, 96);
            error.ForeColor = Color.FromArgb(169, 54, 44);
            error.Dock = DockStyle.Fill;
            error.TextAlign = ContentAlignment.MiddleLeft;
            panel.Controls.Add(error, 0, 0);
            Button cancel = ButtonFor("取消", false);
            cancel.Anchor = AnchorStyles.Right;
            cancel.DialogResult = DialogResult.Cancel;
            CancelButton = cancel;
            Button save = ButtonFor("保存配置", true);
            save.Anchor = AnchorStyles.Right;
            save.Click += delegate { SaveConfiguration(); };
            panel.Controls.Add(cancel, 1, 0);
            panel.Controls.Add(save, 2, 0);
            return panel;
        }

        private static string DefaultArea(string kind) { return kind == S7Memory.Protocol ? "DB" : kind == OpcDevice.Protocol ? "ITEM" : kind == Modbus ? "HR" : "DM"; }

        private static ProtocolDraft DefaultDraft(string kind)
        {
            ProtocolDraft draft = new ProtocolDraft { Port = kind == S7Memory.Protocol ? 102 : kind == Modbus ? 502 : 9600, Station = kind == S7Memory.Protocol ? 2 : 1 };
            draft.Rows.Add(new[] { kind == OpcDevice.Protocol ? "Pump.Speed" : "数据点 1", DefaultArea(kind), kind == S7Memory.Protocol ? "DB1.DBW0" : "0", "0", Normal });
            return draft;
        }

        private void ChangeProtocol()
        {
            string kind = (string)protocol.SelectedItem;
            if (kind == null || kind == activeProtocol) return;
            if (activeProtocol != null)
            {
                grid.EndEdit();
                ProtocolDraft old = new ProtocolDraft { Port = (int)port.Value, Station = (int)station.Value };
                foreach (DataGridViewRow row in grid.Rows)
                    old.Rows.Add(new[] { Cell(row, 0), Cell(row, 1), Cell(row, 2), Cell(row, 3), Cell(row, 4) });
                drafts[activeProtocol] = old;
            }
            grid.Rows.Clear();
            activeProtocol = kind;
            bool modbus = kind == Modbus;
            string[] codes = modbus ? new[] { "COIL", "DI", "HR", "IR" }
                : new[] { "DM", "CIO", "WR", "HRF", "AR" };
            string[] names = modbus ? new[] { "COIL · 线圈", "DI · 离散输入", "HR · 保持寄存器", "IR · 输入寄存器" }
                : new[] { "DM · 数据存储区", "CIO · 通道区", "WR · 工作区", "HR · 保持区", "AR · 辅助区" };
            bool s7 = kind == S7Memory.Protocol, opc = kind == OpcDevice.Protocol;
            if (s7) { codes = new[] { "DB", "M", "I", "Q" }; names = new[] { "DB · 数据块", "M · 标志", "I · 输入", "Q · 输出" }; }
            if (opc) { codes = new[] { "ITEM" }; names = new[] { "OPC Item" }; }
            grid.Columns[0].HeaderText = opc ? "Item ID（点名）" : "点位名称";
            grid.Columns[2].Visible = grid.Columns[1].Visible = !opc;
            adapter.Enabled = ip.Enabled = port.Enabled = station.Enabled = !opc;
            var networkPanel=(TableLayoutPanel)adapterLabel.Parent;
            adapter.Visible=ip.Visible=!opc;
            if(opc){
                networkPanel.Controls.Remove(adapter); networkPanel.Controls.Remove(ip);
                networkPanel.Controls.Add(progIdBox,0,3); networkPanel.Controls.Add(publishOpc,1,3);
            }else if(progIdBox.Parent!=null){
                networkPanel.Controls.Remove(progIdBox); networkPanel.Controls.Remove(publishOpc);
                networkPanel.Controls.Add(adapter,0,3); networkPanel.Controls.Add(ip,1,3);
            }
            adapterLabel.Text=opc?"本机服务名（ProgID，可复制）":"网络适配器";
            ipLabel.Text=opc?"系统服务器目录":"设备 IP（可输入）";
            networkHint.Visible = !opc;
            List<KeyValuePair<string, string>> areas = new List<KeyValuePair<string, string>>();
            for (int i = 0; i < codes.Length; i++) areas.Add(new KeyValuePair<string, string>(codes[i], names[i]));
            areaColumn.DataSource = areas;
            ProtocolDraft draft;
            if (!drafts.TryGetValue(kind, out draft)) draft = DefaultDraft(kind);
            port.Value = draft.Port;
            station.Minimum = modbus || s7 ? 0 : 1;
            station.Maximum = s7 ? 31 : modbus ? 255 : 254;
            station.Value = Math.Max((int)station.Minimum, Math.Min((int)station.Maximum, draft.Station));
            stationLabel.Text = s7 ? "CPU 插槽（机架 0）" : modbus ? "站号（Unit ID）" : "服务端节点号";
            addressHint.Text = modbus ? "地址填从 0 开始的报文偏移。第一个保持寄存器填 HR 0，对应 WinCC 六位 4x 地址 400001。"
                : "普通点填字地址，如 100。报警点填“字.位”，如 100.03 表示第 100 字的第 3 位（0～15）。";
            if (s7) addressHint.Text = "输入绝对地址，例如字 DB1.DBW0、位 DB1.DBX2.0、标志字 MW4 或位 M6.1。";
            if (opc) addressHint.Text = "在客户端选择 OPC DA，复制上方 ProgID。点位名称即 Item ID，普通点为 UInt16，报警点为 BOOL。";
            foreach (string[] row in draft.Rows) AppendRow(row);
            error.Text = String.Empty;
        }

        private static string Cell(DataGridViewRow row, int index)
        {
            return Convert.ToString(row.Cells[index].Value, CultureInfo.InvariantCulture);
        }

        private static string AddressText(int word, int bit, bool withBit)
        {
            string address = word.ToString(CultureInfo.InvariantCulture);
            return withBit ? address + "." + bit.ToString("D2", CultureInfo.InvariantCulture) : address;
        }

        private static bool ParseAddress(string text, bool withBit, out int word, out int bit)
        {
            word = 0;
            bit = 0;
            string[] parts = text.Trim().Split('.');
            return parts.Length == (withBit ? 2 : 1)
                && Int32.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out word) && word <= 65535
                && (!withBit || (Int32.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out bit) && bit <= 15));
        }

        private void ConfigureRow(DataGridViewRow row)
        {
            bool alarm = Cell(row, 4) == Alarm;
            bool fixedArea = alarm && activeProtocol == Modbus;
            var areaCell = (DataGridViewComboBoxCell)row.Cells[1];
            if (fixedArea) areaCell.Value = "COIL";
            areaCell.ReadOnly = fixedArea;
            areaCell.DisplayStyle = fixedArea ? DataGridViewComboBoxDisplayStyle.Nothing : DataGridViewComboBoxDisplayStyle.DropDownButton;
            string initial = Cell(row, 3), addr = Cell(row, 2);
            int word, bit;
            PointConfig converted;
            if (activeProtocol == S7Memory.Protocol && S7Memory.Parse(Cell(row, 1), addr, !alarm, out converted))
            {
                converted.IsAlarm = alarm; converted.Bit = 0;
                row.Cells[2].Value = S7Memory.Address(converted);
            }
            if (alarm && !(row.Cells[3] is DataGridViewComboBoxCell))
            {
                var choice = new DataGridViewComboBoxCell { FlatStyle = FlatStyle.Flat };
                choice.Items.AddRange("False", "True");
                int value;
                bool enabled = initial == "True" || (Int32.TryParse(initial, out value) && (value & 1) != 0);
                choice.Value = enabled.ToString();
                row.Cells[3] = choice;
                if (activeProtocol == Fins && ParseAddress(addr, false, out word, out bit))
                    row.Cells[2].Value = AddressText(word, 0, true);
            }
            else if (!alarm && row.Cells[3] is DataGridViewComboBoxCell)
            {
                int value = initial == "True" ? 1 : 0;
                if (ParseAddress(addr, true, out word, out bit))
                {
                    row.Cells[2].Value = AddressText(word, 0, false);
                    value <<= bit;
                }
                row.Cells[3] = new DataGridViewTextBoxCell { Value = value.ToString(CultureInfo.InvariantCulture) };
            }
        }

        private int AppendRow(string[] fields)
        {
            int index = grid.Rows.Add(fields);
            ConfigureRow(grid.Rows[index]);
            // An unfinished address in a protocol draft must survive a round trip.
            grid.Rows[index].Cells[2].Value = fields[2];
            return index;
        }

        private void AddPoint(bool alarm)
        {
            grid.EndEdit();
            string area = grid.CurrentRow == null ? DefaultArea(activeProtocol) : Cell(grid.CurrentRow, 1);
            if (String.IsNullOrEmpty(area)) area = DefaultArea(activeProtocol);
            if (activeProtocol == S7Memory.Protocol || activeProtocol == OpcDevice.Protocol)
            {
                string address = "0";
                if (activeProtocol == S7Memory.Protocol)
                {
                    PointConfig p;
                    string bank = area == "DB" ? "DB1" : area;
                    if (grid.CurrentRow != null && S7Memory.Parse(area, Cell(grid.CurrentRow,2), Cell(grid.CurrentRow,4)==Alarm, out p)) bank = p.Area;
                    var occupied = new HashSet<int>();
                    foreach (DataGridViewRow row in grid.Rows)
                        if (S7Memory.Parse(Cell(row,1), Cell(row,2), Cell(row,4)==Alarm, out p) && p.Area==bank)
                        { occupied.Add(p.Address); if (!p.IsAlarm) occupied.Add(p.Address+1); }
                    int next = 0;
                    while(next < 65536 && (occupied.Contains(next) || (!alarm && occupied.Contains(next+1)))) next += alarm ? 1 : 2;
                    if(next > (alarm ? 65535 : 65534)) { error.Text="该区域没有可用地址。"; return; }
                    address = S7Memory.Address(new PointConfig { Area=bank, Address=next, IsAlarm=alarm });
                }
                var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (DataGridViewRow row in grid.Rows) usedNames.Add(Cell(row,0));
                int suffix=grid.Rows.Count+1; string pointName;
                do { pointName=(activeProtocol == OpcDevice.Protocol ? (alarm ? "Alarm." : "Tag.") : (alarm ? "报警点 " : "数据点 ")) + suffix++; } while(usedNames.Contains(pointName));
                int indexNew=AppendRow(new[]{pointName, area, address, alarm ? "False" : "0", alarm ? Alarm : Normal});
                grid.CurrentCell=grid.Rows[indexNew].Cells[0]; grid.Focus(); grid.BeginEdit(true);
                return;
            }
            if (alarm && activeProtocol == Modbus) area = "COIL";
            bool withBit = alarm && activeProtocol == Fins;
            int capacity = withBit ? 65536 * 16 : 65536;
            int start = 0, word, bit;
            if (grid.CurrentRow != null && Cell(grid.CurrentRow, 1) == area)
            {
                bool selectedBit = activeProtocol == Fins && Cell(grid.CurrentRow, 4) == Alarm;
                if (ParseAddress(Cell(grid.CurrentRow, 2), selectedBit, out word, out bit))
                    start = (withBit ? word * 16 + (selectedBit ? bit + 1 : 0) : word + 1) % capacity;
            }
            HashSet<int> used = new HashSet<int>();
            foreach (DataGridViewRow row in grid.Rows)
            {
                bool bitRow = activeProtocol == Fins && Cell(row, 4) == Alarm;
                if (Cell(row, 1) != area || !ParseAddress(Cell(row, 2), bitRow, out word, out bit)) continue;
                if (withBit && bitRow) used.Add(word * 16 + bit);
                if (!withBit && !bitRow) used.Add(word);
            }
            if (used.Count == capacity)
            {
                error.Text = "该存储区的地址已全部使用。";
                return;
            }
            while (used.Contains(start)) start = (start + 1) % capacity;
            word = withBit ? start / 16 : start;
            bit = withBit ? start % 16 : 0;
            int initial = 0;
            if (activeProtocol == Fins)
            {
                foreach (DataGridViewRow row in grid.Rows)
                {
                    int otherWord, otherBit, value;
                    bool otherIsBit = Cell(row, 4) == Alarm;
                    if (otherIsBit == withBit || Cell(row, 1) != area ||
                        !ParseAddress(Cell(row, 2), otherIsBit, out otherWord, out otherBit) || otherWord != word) continue;
                    if (otherIsBit && Cell(row, 3) == "True") initial |= 1 << otherBit;
                    else if (!otherIsBit && Int32.TryParse(Cell(row, 3), out value)) initial = (value >> bit) & 1;
                }
            }
            int index = AppendRow(new[] { (alarm ? "报警点 " : "数据点 ") + (grid.Rows.Count + 1), area,
                AddressText(word, bit, withBit), alarm ? (initial != 0).ToString() : initial.ToString(CultureInfo.InvariantCulture),
                alarm ? Alarm : Normal });
            grid.CurrentCell = grid.Rows[index].Cells[0];
            grid.Focus();
            grid.BeginEdit(true);
        }

        private static bool IsIPv4(string text)
        {
            string[] parts = text.Split('.');
            if (parts.Length != 4) return false;
            foreach (string part in parts)
            {
                byte number;
                if (!Byte.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out number) ||
                    part != number.ToString(CultureInfo.InvariantCulture)) return false;
            }
            return true;
        }

        private void PointError(DataGridViewRow row, int column, string message)
        {
            grid.CurrentCell = row.Cells[column];
            grid.Focus();
            error.Text = String.Format("第 {0} 行{1}", row.Index + 1, message);
        }

        private void SaveConfiguration()
        {
            grid.EndEdit();
            string name = deviceName.Text.Trim();
            if (name.Length == 0) { error.Text = "请填写设备名称。"; deviceName.Focus(); return; }
            bool opc = activeProtocol == OpcDevice.Protocol;
            string bindIP = opc ? "127.0.0.1" : ip.Text.Trim();
            if (!IsIPv4(bindIP)) { error.Text = "请输入有效的 IPv4 地址，例如 192.168.1.10。"; ip.Focus(); return; }
            if (!opc && !ValidateBinding(IPAddress.Parse(bindIP))) return;
            List<PointConfig> points = new List<PointConfig>();
            var areas = (List<KeyValuePair<string, string>>)areaColumn.DataSource;
            foreach (DataGridViewRow row in grid.Rows)
            {
                string pointName = Cell(row, 0).Trim(), area = Cell(row, 1);
                if (pointName.Length == 0) { PointError(row, 0, "缺少点位名称。"); return; }
                if (!areas.Exists(a => a.Key == area)) { PointError(row, 1, "需要选择存储区。"); return; }
                string type = Cell(row, 4);
                if (type != Alarm && type != Normal) { PointError(row, 4, "需要选择点位类型。"); return; }
                bool alarm = type == Alarm;
                bool withBit = alarm && activeProtocol == Fins;
                int address, bit, value;
                if (activeProtocol == S7Memory.Protocol)
                {
                    PointConfig parsed;
                    if (!S7Memory.Parse(area, Cell(row,2), alarm, out parsed)) { PointError(row,2,"的 S7 地址与区域或点位类型不匹配。例如 DB1.DBW0 或 DB1.DBX2.0。"); return; }
                    area=parsed.Area; address=parsed.Address; bit=parsed.Bit;
                }
                else if (opc) { address=points.Count; bit=0; }
                else if (!ParseAddress(Cell(row, 2), withBit, out address, out bit))
                { PointError(row, 2, withBit ? "的地址须为“字.位”，字为 0～65535，位为 0～15。" : "的地址须为 0～65535 的整数。"); return; }
                int limit = area == "COIL" || area == "DI" ? 1 : 65535;
                if (alarm)
                {
                    bool enabled;
                    if (!Boolean.TryParse(Cell(row, 3), out enabled)) { PointError(row, 3, "需要选择 True 或 False。"); return; }
                    value = enabled ? 1 : 0;
                }
                else if (!Int32.TryParse(Cell(row, 3).Trim(), NumberStyles.None, CultureInfo.InvariantCulture,
                    out value) || value > limit) { PointError(row, 3, "的初始值须为 0～" + limit + " 的整数。"); return; }
                points.Add(new PointConfig { Name = pointName, Area = area, Address = address, Bit = bit,
                    IsAlarm = alarm, Value = value });
            }
            try { ConfigStore.ValidatePoints(activeProtocol, points); }
            catch (System.IO.InvalidDataException ex) { error.Text = ex.Message; return; }
            LanNetwork selected = adapter.SelectedItem as LanNetwork;
            bool offline = ReferenceEquals(adapter.SelectedItem, offlineEntry);
            Result = new DeviceConfig { Id = id, Name = name, Protocol = activeProtocol, BindIP = bindIP,
                AdapterId = opc ? "" : selected == null ? (offline ? initialConfig.AdapterId : "") : selected.Id,
                PrefixLength = opc ? 0 : selected == null ? (offline ? initialConfig.PrefixLength : 0) : selected.Prefix,
                Port = (int)port.Value, UnitId = activeProtocol == Modbus ? (int)station.Value : 1,
                AddressGroup = initialConfig != null && initialConfig.Protocol == activeProtocol ? initialConfig.AddressGroup : "",
                OpcCatalogEnabled = opc && publishOpc.Checked,
                S7Slot = activeProtocol == S7Memory.Protocol ? (int)station.Value : 2,
                FinsNode = activeProtocol == Fins ? (int)station.Value : 1, Points = points };
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}
