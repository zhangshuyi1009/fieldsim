using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Net.Sockets;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace FieldSim
{
    internal sealed class MainForm : Form
    {
        readonly EventLog journal = new EventLog();
        readonly List<DeviceHost> hosts;
        readonly Dictionary<DeviceHost,string> transitions = new Dictionary<DeviceHost,string>();
        readonly Panel rail = new Panel(), desk = new Panel();
        readonly RailButton[] nav = { new RailButton("设备总览","devices"),new RailButton("数据监视","monitor"),new RailButton("通信日志","logs") };
        readonly Label heading=Palette.Label("",21,Palette.Ink,true), sub=Palette.Label("",10.5f,Palette.Muted);
        readonly Label railFoot=Palette.Label("FieldSim    /    v1.5",10,Color.FromArgb(193,213,216));
        readonly FlatAction lastFault=new FlatAction("查看最近错误",Color.FromArgb(255,234,224),Color.FromArgb(130,49,26),Color.Transparent,null);
        readonly ToolTip errorTip=new ToolTip {AutoPopDelay=20000};
        LogEntry shownError;
        readonly Panel[] pages = { new Panel(),new Panel(),new Panel() };
        readonly FlatAction import=Secondary("批量导入");
        readonly FlatAction create=Primary("添加设备","plus");
        readonly Metric[] metrics = { new Metric("设备总数","devices",Palette.Teal,Palette.Mint),
            new Metric("运行中","monitor",Color.FromArgb(44,109,165),Color.FromArgb(232,241,251)),
            new Metric("客户端连接","link",Color.FromArgb(128,93,164),Color.FromArgb(242,236,248)) };
        readonly Card deviceCard=new Card(), recentCard=new Card(), pointCard=new Card(), logCard=new Card();
        readonly Label listTitle=Section("设备列表"), recentTitle=Section("最近动态"), pointsTitle=Section("实时数据点"), logsTitle=Section("事件记录");
        readonly Label noDevices=Palette.Label("暂无设备，点击右上角「添加设备」开始配置。",10,Palette.Muted);
        readonly Label emptyPoints=Palette.Label("此设备尚未配置数据点。",10,Palette.Muted);
        readonly Label monLabel=Palette.Label("选择设备",10.5f,Palette.Muted), monStatus=Palette.Label("",10.5f,Palette.Muted);
        readonly ComboBox picker=new ComboBox();
        readonly FlatAction remove=Secondary("移除设备"), more=Secondary("全部日志"), setValue=Primary("修改数值",null);
        readonly SimGrid devices=new SimGrid(), points=new SimGrid(), logs=new SimGrid();
        readonly Label[] recentRows = new Label[3], recentTimes=new Label[3];
        readonly Timer timer=new Timer { Interval=400 };
        List<LogEntry> logItems = new List<LogEntry>();
        long recentVersion=-1, logVersion=-1;
        int page;
        bool ready;

        internal MainForm(List<DeviceConfig> configs)
        {
            hosts=configs.Select(c=>new DeviceHost(c,journal)).ToList();
            Text="FieldSim · 工业设备仿真器"; Font=Palette.Font(10.5f); BackColor=Palette.Paper;
            AutoScaleMode=AutoScaleMode.None; StartPosition=FormStartPosition.CenterScreen;
            var work=Screen.FromPoint(Cursor.Position).WorkingArea;
            MinimumSize=new Size(Math.Min(Palette.Px(900),work.Width),Math.Min(Palette.Px(540),work.Height));
            Size=new Size(Math.Min(Palette.Px(1190),work.Width),Math.Min(Palette.Px(770),work.Height));
            Icon=System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            Sidebar();
            rail.Controls.Add(lastFault); lastFault.Visible=false;
            lastFault.Click+=delegate {ShowEvent(journal.LastError);};
            desk.BackColor=Palette.Paper; Controls.Add(desk);
            desk.Controls.AddRange(new Control[]{heading,sub,create,import});
            foreach(var p in pages) { p.BackColor=Palette.Paper; desk.Controls.Add(p); }
            import.Click+=delegate { ImportDevices(); };
            create.Click+=delegate { Edit(null); };
            BuildOverview(); BuildMonitor(); BuildLog();
            journal.Add("工作台","系统","已载入 " + hosts.Count + " 台设备");
            ready=true; Navigate(0); ReloadDevices(null);
            timer.Tick+=delegate { RefreshLive(); }; timer.Start();
            Resize+=delegate { Arrange(); }; Arrange();
            FormClosed+=delegate { timer.Stop(); foreach(var h in hosts) h.Shutdown(); timer.Dispose(); errorTip.Dispose(); };
        }
        static FlatAction Primary(string s,string icon) { return new FlatAction(s,Palette.Teal,Color.White,Color.Transparent,icon); }
        static FlatAction Secondary(string s) { return new FlatAction(s,Color.White,Palette.Muted,Palette.Line,null); }
        static Label Section(string s) { return Palette.Label(s,12.5f,Palette.Ink,true); }
        static void Place(Control c,int left,int top,int width,int height)
        {
            int x=Palette.Px(left),y=Palette.Px(top);
            c.SetBounds(x,y,Math.Max(1,Palette.Px(left+width)-x),Math.Max(1,Palette.Px(top+height)-y));
        }
        void Sidebar()
        {
            rail.BackColor=Palette.Navy; Controls.Add(rail);
            var brand=new Label { Text="FieldSim", AutoSize=true, Font=new Font("Segoe UI",18,FontStyle.Bold),
                ForeColor=Color.White, BackColor=Color.Transparent, Location=new Point(Palette.Px(58),Palette.Px(32)) };
            rail.Controls.Add(brand);
            var descriptor=Palette.Label("工业设备仿真器",10,Color.FromArgb(188,208,211));
            Place(descriptor,22,75,140,25); rail.Controls.Add(descriptor);
            rail.Paint+=delegate(object s,PaintEventArgs e) {
                Palette.Round(e.Graphics,new Rectangle(Palette.Px(20),Palette.Px(34),Palette.Px(33),Palette.Px(33)),Palette.Px(8),Palette.Teal,Color.Transparent);
                Palette.Icon(e.Graphics,"logo",Palette.Px(25),Palette.Px(39),Palette.Px(23),Color.White);
                using(var p=new Pen(Color.FromArgb(52,75,82))) {
                    int x=Palette.Px(20),y=Palette.Px(119),bottom=rail.Height-Palette.Px(57);
                    e.Graphics.DrawLine(p,x,y,rail.Width-x,y); e.Graphics.DrawLine(p,x,bottom,rail.Width-x,bottom);
                }
            };
            for(int i=0;i<nav.Length;i++)
            {
                int dest=i;
                nav[i].Click+=delegate { Navigate(dest); }; rail.Controls.Add(nav[i]);
            }
            rail.Controls.Add(railFoot);
        }
        void BuildOverview()
        {
            foreach(var m in metrics) pages[0].Controls.Add(m);
            pages[0].Controls.AddRange(new Control[]{deviceCard,recentCard});
            deviceCard.Controls.AddRange(new Control[]{listTitle,remove,devices,noDevices});
            devices.Col("name","设备名称",132); devices.Col("proto","通信协议",105);
            devices.Col("endpoint","地址 / ProgID",149); devices.Col("count","点数",50);
            devices.Col("state","状态",90); devices.Col("edit","",52); devices.Col("run","",52);
            devices.Columns[0].DefaultCellStyle.Font=Palette.Font(11,true);
            foreach(int i in new[]{5,6})
            {
                devices.Columns[i].DefaultCellStyle.ForeColor=Palette.Teal;
                devices.Columns[i].DefaultCellStyle.SelectionForeColor=Palette.Teal;
            }
            devices.RowTemplate.Height=Palette.Px(48); devices.CellPainting+=PaintDeviceCell;
            devices.CellClick+=delegate(object sender,DataGridViewCellEventArgs e) {
                if(e.RowIndex<0) return; var h=(DeviceHost)devices.Rows[e.RowIndex].Tag;
                if(e.ColumnIndex==5) Edit(h); else if(e.ColumnIndex==6) Toggle(h);
            };
            devices.CellDoubleClick+=delegate(object sender,DataGridViewCellEventArgs e) {
                if(e.RowIndex>=0 && e.ColumnIndex>=0 && e.ColumnIndex<5) Edit((DeviceHost)devices.Rows[e.RowIndex].Tag);
            };
            devices.CellMouseEnter+=delegate(object sender,DataGridViewCellEventArgs e) { devices.Cursor=e.RowIndex>=0 && e.ColumnIndex>=5?Cursors.Hand:Cursors.Default; };
            devices.SelectionChanged+=delegate { remove.Enabled=SelectedHost()!=null; };
            devices.KeyDown+=delegate(object sender,KeyEventArgs e) {
                if(e.KeyCode!=Keys.Enter || devices.CurrentCell==null) return;
                e.Handled=true; e.SuppressKeyPress=true;
                var h=SelectedHost(); if(h!=null){ if(devices.CurrentCell.ColumnIndex==6) Toggle(h); else Edit(h); }
            };
            remove.Click+=delegate { RemoveDevice(); };
            more.Click+=delegate { Navigate(2); };
            recentCard.Controls.AddRange(new Control[]{recentTitle,more});
            for(int i=0;i<recentRows.Length;i++)
            {
                recentTimes[i]=Palette.Label("",10.5f,Palette.Muted);
                recentRows[i]=Palette.Label("",10.5f,Palette.Ink);
                recentCard.Controls.AddRange(new Control[]{recentTimes[i],recentRows[i]});
            }
        }
        void PaintDeviceCell(object sender,DataGridViewCellPaintingEventArgs e)
        {
            if(e.RowIndex<0 || (e.ColumnIndex!=1 && e.ColumnIndex!=4)) return;
            e.Paint(e.CellBounds, DataGridViewPaintParts.Background|DataGridViewPaintParts.SelectionBackground|DataGridViewPaintParts.Border);
            string s=Convert.ToString(e.FormattedValue);
            int pillHeight=Math.Max(Palette.Px(26),e.CellStyle.Font.Height+Palette.Px(3));
            int x=e.CellBounds.X+Palette.Px(6),y=e.CellBounds.Y+(e.CellBounds.Height-pillHeight)/2;
            bool status=e.ColumnIndex==4, active=s=="运行中", fins=s=="FINS/TCP";
            Color fill=status?(active?Palette.Mint:Color.FromArgb(238,241,242)):(fins?Color.FromArgb(237,235,248):Color.FromArgb(229,241,249));
            Color ink=status?(active?Palette.Teal:Palette.Muted):(fins?Color.FromArgb(96,78,148):Color.FromArgb(46,103,145));
            int w=Math.Min(e.CellBounds.Width-Palette.Px(9),TextRenderer.MeasureText(e.Graphics,s,e.CellStyle.Font).Width+Palette.Px(status?18:8));
            Palette.Round(e.Graphics,new Rectangle(x,y,w,pillHeight),Palette.Px(status?12:4),fill,Color.Transparent);
            if(status) using(var b=new SolidBrush(ink)) e.Graphics.FillEllipse(b,x+Palette.Px(7),y+(pillHeight-Palette.Px(6))/2,Palette.Px(6),Palette.Px(6));
            int offset=Palette.Px(status?13:0);
            Palette.Text(e.Graphics,s,e.CellStyle.Font,new Rectangle(x+offset,y,w-offset,pillHeight),ink,true);
            e.Handled=true;
        }
        void BuildMonitor()
        {
            pages[1].Controls.AddRange(new Control[]{monLabel,picker,monStatus,pointCard});
            picker.DropDownStyle=ComboBoxStyle.DropDownList; picker.Font=Palette.Font(11);
            picker.SelectedIndexChanged+=delegate { LoadPoints(); };
            pointCard.Controls.AddRange(new Control[]{pointsTitle,setValue,points,emptyPoints});
            points.Col("point","点位名称",155); points.Col("area","数据区",61); points.Col("addr","地址",65);
            points.Col("initial","配置初值",78); points.Col("live","当前值",115);
            points.Col("type","类型",85); points.Columns["type"].DisplayIndex=1;
            points.Columns[4].DefaultCellStyle.Font=Palette.Font(11,true); points.Columns[4].DefaultCellStyle.ForeColor=Palette.Teal;
            points.CellFormatting+=FormatAlarm;
            points.CurrentCellChanged+=delegate { UpdateWriteAction(); };
            setValue.Click+=delegate { WriteValue(); };
            points.CellDoubleClick+=delegate(object s,DataGridViewCellEventArgs e){if(e.RowIndex>=0) WriteValue();};
        }
        void BuildLog()
        {
            pages[2].Controls.Add(logCard); logCard.Controls.AddRange(new Control[]{logsTitle,logs});
            logs.Col("time","本机时间",125); logs.Col("dev","设备",110); logs.Col("kind","类型",55); logs.Col("msg","事件详情",280);
            logs.RowTemplate.Height=Palette.Px(40);
            logs.VirtualMode=true;
            logs.CellDoubleClick+=delegate(object s,DataGridViewCellEventArgs e){if(e.RowIndex>=0 && e.RowIndex<logItems.Count) ShowEvent(logItems[e.RowIndex]);};
            logs.KeyDown+=delegate(object s,KeyEventArgs e){
                if(e.KeyCode==Keys.Enter && logs.CurrentRow!=null && logs.CurrentRow.Index<logItems.Count)
                { e.SuppressKeyPress=true; ShowEvent(logItems[logs.CurrentRow.Index]); }
            };
            logs.CellValueNeeded+=delegate(object s,DataGridViewCellValueEventArgs e) {
                if(e.RowIndex<0 || e.RowIndex>=logItems.Count) return;
                var item=logItems[e.RowIndex];
                switch(e.ColumnIndex)
                {
                    case 0: e.Value=item.Time.ToString("MM-dd HH:mm:ss"); break;
                    case 1: e.Value=item.Device; break;
                    case 2: e.Value=item.Kind; break;
                    case 3: e.Value=item.Message; break;
                }
            };
        }
        void Arrange()
        {
            if(!ready) return;
            int height=(int)Math.Round(ClientSize.Height/Palette.DpiScale), width=(int)Math.Round(ClientSize.Width/Palette.DpiScale);
            int rw=width<1050?166:188, pad=width<1050?20:28;
            Place(rail,0,0,rw,height); Place(desk,rw,0,width-rw,height);
            for(int i=0;i<nav.Length;i++) Place(nav[i],12,144+49*i,rw-24,42);
            Place(railFoot,22,height-49,rw-27,32); Place(lastFault,12,height-108,rw-24,38); rail.Invalidate();
            int w=width-rw-2*pad, h=height-122;
            Place(heading,pad,16,w-252,50); Place(sub,pad+2,66,w-2,26);
            Place(import,pad+w-240,22,110,42); Place(create,pad+w-118,22,118,42);
            foreach(var p in pages) Place(p,pad,102,w,h);
            int gap=12, m=(w-gap*2)/3;
            for(int i=0;i<metrics.Length;i++) Place(metrics[i], i*(m+gap),0,i==2?w-2*(m+gap):m,94);
            int recentH=h>=506?151:0;
            int deviceHeight=h-110-(recentH==0?0:recentH+14);
            recentCard.Visible=recentH>0;
            Place(deviceCard,0,110,w,deviceHeight); Place(recentCard,0,h-recentH,w,recentH);
            Place(listTitle,17,9,180,35); Place(remove,w-112,9,94,34);
            Place(devices,1,54,w-2,deviceHeight-55); Place(noDevices,20,94,w-40,36);
            Place(recentTitle,17,8,200,33); Place(more,w-112,8,94,33);
            for(int i=0;i<3;i++) { Place(recentTimes[i],19,47+i*29,83,27); Place(recentRows[i],106,47+i*29,w-124,27); }
            Place(monLabel,0,0,77,32); Place(picker,82,1,212,32); Place(monStatus,311,0,w-312,32);
            Place(pointCard,0,52,w,h-52); Place(pointsTitle,17,9,196,36); Place(setValue,w-120,10,102,34);
            Place(points,1,55,w-2,h-108); Place(emptyPoints,19,101,w-40,32);
            Place(logCard,0,0,w,h); Place(logsTitle,17,9,w-32,36); Place(logs,1,55,w-2,h-56);
        }
        void Navigate(int dest)
        {
            page=dest;
            string[] titles={"设备总览","数据监视","通信日志"};
            string[] descriptions={"管理仿真设备、监听端口与连接状态。","查看设备点位的实时值，或手动写入仿真数据。","保留最近 500 条记录。双击一行或按 Enter 查看、复制完整详情。"};
            heading.Text=titles[dest]; sub.Text=descriptions[dest]; import.Visible=create.Visible=dest==0;
            for(int i=0;i<pages.Length;i++){pages[i].Visible=i==dest;nav[i].Active=i==dest;nav[i].Invalidate();}
            RefreshLive();
        }
        DeviceHost SelectedHost() { return devices.CurrentRow==null?null:devices.CurrentRow.Tag as DeviceHost; }
        DeviceHost MonitorHost() { var cfg=picker.SelectedItem as DeviceConfig; return cfg==null?null:hosts.Find(h=>h.Config.Id==cfg.Id); }
        void ReloadDevices(string selectId)
        {
            var current=MonitorHost(); string monitored=current==null?null:current.Config.Id;
            devices.Rows.Clear(); picker.Items.Clear();
            foreach(var h in hosts)
            {
                var d=h.Config; int index=devices.Rows.Add(d.Name,d.Protocol,d.Endpoint,d.Points.Count,h.Running?"运行中":"已停止","配置",h.Running?"停止":"启动");
                devices.Rows[index].Tag=h; picker.Items.Add(d);
                if(d.Id==selectId) devices.CurrentCell=devices.Rows[index].Cells[0];
            }
            int pick=hosts.FindIndex(h=>h.Config.Id==(monitored??selectId));
            if(hosts.Count>0) picker.SelectedIndex=Math.Max(0,pick);
            noDevices.Visible=hosts.Count==0; noDevices.BringToFront(); remove.Enabled=SelectedHost()!=null;
            LoadPoints(); RefreshLive();
        }
        void LoadPoints()
        {
            points.Rows.Clear(); var host=MonitorHost();
            if(host!=null) foreach(var pt in host.Config.Points)
            {
                object initial=pt.IsAlarm?(object)(pt.Value!=0):pt.Value;
                int i=points.Rows.Add(pt.Name,AreaName(pt.Area),PointAddress(pt),initial,initial,pt.IsAlarm?"报警 BOOL":"普通点");
                points.Rows[i].Tag=pt;
            }
            UpdateWriteAction();
            setValue.Enabled=points.Rows.Count>0; emptyPoints.Visible=points.Rows.Count==0;
            emptyPoints.Text=host==null?"先在设备总览中添加一台设备。":"此设备尚未配置数据点。"; emptyPoints.BringToFront();
            if(page==1) RefreshLive();
        }
        static string AreaName(string area) { return area=="HRF"?"HR":area; }
        void UpdateWriteAction()
        {
            var selected=points.CurrentRow==null?null:points.CurrentRow.Tag as PointConfig;
            setValue.Text=selected!=null && selected.IsAlarm?"写入 BOOL":"修改数值";
        }
        internal static string PointAddress(PointConfig pt)
        {
            if(pt.Area=="ITEM") return pt.Name;
            if(S7Memory.IsDB(pt.Area) || pt.Area=="M" || pt.Area=="I" || pt.Area=="Q") return S7Memory.Address(pt);
            return pt.IsAlarm && pt.Area!="COIL"?pt.Address+"."+pt.Bit.ToString("D2"):pt.Address.ToString();
        }
        static void FormatAlarm(object sender,DataGridViewCellFormattingEventArgs e)
        {
            if(e.RowIndex<0 || e.ColumnIndex!=4 || !(e.Value is bool)) return;
            bool active=(bool)e.Value;
            e.Value=active?"True · 报警":"False · 正常";
            var ink=active?Color.FromArgb(172,54,42):Palette.Teal;
            e.CellStyle.ForeColor=ink; e.CellStyle.SelectionForeColor=ink;
            e.FormattingApplied=true;
        }
        void RefreshLive()
        {
            if(!ready) return;
            var fault=journal.LastError;
            if(fault!=shownError)
            {
                shownError=fault; lastFault.Visible=fault!=null;
                errorTip.SetToolTip(lastFault,fault==null?"":fault.FullText);
            }
            if(page==0)
            {
                metrics[0].Set(hosts.Count); metrics[1].Set(hosts.Count(h=>h.Running)); metrics[2].Set(hosts.Sum(h=>h.Connections));
                foreach(DataGridViewRow row in devices.Rows)
                {
                    var h=row.Tag as DeviceHost; if(h==null) continue;
                    string state;
                    bool pending=transitions.TryGetValue(h,out state);
                    if(!pending) state=h.Running?"运行中":"已停止";
                    if(!Equals(row.Cells[4].Value,state)){row.Cells[4].Value=state;row.Cells[6].Value=pending?"…":(h.Running?"停止":"启动");}
                }
                long v=journal.Version; if(v==recentVersion) return; recentVersion=v;
                var events=journal.Recent(3);
                for(int i=0;i<3;i++)
                {
                    var ev=i<events.Count?events[i]:null;
                    recentTimes[i].Text=ev==null?"":ev.Time.ToString("HH:mm:ss");
                    recentRows[i].Text=ev==null?"":ev.Device+"    ·    "+ev.Message;
                }
            }
            else if(page==1)
            {
                var h=MonitorHost();
                monStatus.Text=h==null?"":h.Config.Protocol+"    ·    "+(h.Running?"运行中":"已停止")+"    ·    "+h.Connections+" 个连接";
                if(h==null) return;
                foreach(DataGridViewRow row in points.Rows)
                {
                    var pt=(PointConfig)row.Tag; ushort val;
                    if(h.Memory.TryReadPoint(pt,out val) && Convert.ToInt32(row.Cells[4].Value)!=val)
                        row.Cells[4].Value=pt.IsAlarm?(object)(val!=0):(int)val;
                }
            }
            else
            {
                long v=journal.Version; if(v==logVersion) return;
                int top=logs.FirstDisplayedScrollingRowIndex;
                long anchor=top>0 && top<logItems.Count?logItems[top].Sequence:0;
                logItems=journal.Recent(500); logs.RowCount=logItems.Count;
                if(logItems.Count>0)
                {
                    int row=anchor==0?0:logItems.FindIndex(item=>item.Sequence==anchor);
                    logs.FirstDisplayedScrollingRowIndex=row<0?logItems.Count-1:row;
                }
                logs.Invalidate(); logVersion=v;
            }
        }
        async void Toggle(DeviceHost h)
        {
            if(transitions.ContainsKey(h)) return;
            bool stopping=h.Running;
            try
            {
                if(!h.Config.OpcCatalogEnabled && (h.Config.BindIP=="127.0.0.1" || h.Config.BindIP=="0.0.0.0"))
                {
                    if(stopping) h.Stop(); else h.Start();
                }
                else
                {
                    transitions.Add(h,stopping?"停止中":"启动中"); RefreshLive();
                    await Task.Run(delegate { if(stopping) h.Stop(); else h.Start(); });
                }
            }
            catch(SocketException ex)
            {
                string msg=ex.SocketErrorCode==SocketError.AddressAlreadyInUse?"这个 IP 和端口已被占用，请更换设备 IP 或端口。":
                    ex.SocketErrorCode==SocketError.AddressNotAvailable?"监听 IP 当前不可用。请在设备配置中选择网卡，并填写该网段的设备 IP。":ex.Message;
                journal.Add(h.Config.Name,"异常",msg); if(!IsDisposed) Info(msg,"设备操作失败");
            }
            catch(Exception ex){ journal.Add(h.Config.Name,"异常",ex.ToString()); if(!IsDisposed) Info(ex.ToString(),"设备操作失败"); }
            finally { transitions.Remove(h); if(!IsDisposed && !Disposing) RefreshLive(); }
        }
        void Edit(DeviceHost host)
        {
            if(host!=null && transitions.ContainsKey(host)) return;
            if(host!=null && host.Running){Info("请先停止这台设备，再修改通信参数和点位。","设备正在运行");return;}
            using(var ed=new DeviceEditor(host==null?null:host.Config,hosts.Select(h=>h.Config)))
            {
                if(ed.ShowDialog(this)!=DialogResult.OK) return;
                var d=ed.Result; var replace=new DeviceHost(d,journal);
                var next=hosts.Select(h=>h.Config).ToList(); int i=host==null?-1:hosts.IndexOf(host);
                if(i<0) next.Add(d);else next[i]=d;
                if(!Save(next)) return;
                if(i<0) hosts.Add(replace); else hosts[i]=replace;
                journal.Add(d.Name,"配置",i<0?"已创建设备":"配置已保存，数据点已加载初值"); ReloadDevices(d.Id);
            }
        }
        void ImportDevices()
        {
            var unavailable=new HashSet<DeviceConfig>(hosts.Where(h=>h.Running || transitions.ContainsKey(h)).Select(h=>h.Config));
            using(var dialog=new ImportDialog(hosts.Select(h=>h.Config).ToList(),unavailable))
                if(dialog.ShowDialog(this)==DialogResult.OK)ApplyImport(dialog.Batch);
        }

        internal void ApplyImport(BatchImport batch)
        {
            if(batch==null || batch.Errors.Count!=0 || !batch.Changes.Any())return;
            var next=new List<DeviceHost>(hosts);
            var positions=hosts.Select((h,i)=>new {h.Config,Index=i}).ToDictionary(x=>x.Config,x=>x.Index);
            foreach(var device in batch.Changes)
            {
                var replacement=new DeviceHost(device.Config,journal);
                if(device.Original==null){next.Add(replacement);continue;}
                int index=positions[device.Original];
                var old=hosts[index];
                if(old.Running || transitions.ContainsKey(old))
                {
                    Info(old.Config.Name+" 正在运行，请停止后重试。","未导入");
                    return;
                }
                foreach(var point in old.Config.Points)
                {
                    ushort value;
                    if(old.Memory.TryReadPoint(point,out value))replacement.Memory.TryWritePoint(point,value);
                }
                next[index]=replacement;
            }
            if(!Save(next.Select(h=>h.Config).ToList()))return;
            hosts.Clear();
            hosts.AddRange(next);
            journal.Add("工作台","配置","批量导入完成。"+batch.Summary);
            ReloadDevices(batch.Changes.First().Config.Id);
        }

        void RemoveDevice()
        {
            var h=SelectedHost(); if(h==null) return;
            if(transitions.ContainsKey(h)) return;
            if(h.Running){ Info("请先停止这台设备，再移除配置。","设备正在运行");return; }
            if(MessageBox.Show(this,"移除「"+h.Config.Name+"」及其所有点位配置？","移除设备",MessageBoxButtons.OKCancel,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)!=DialogResult.OK) return;
            if(!Save(hosts.Where(x=>x!=h).Select(x=>x.Config).ToList())) return;
            hosts.Remove(h);journal.Add(h.Config.Name,"配置","已移除设备");ReloadDevices(null);
        }
        bool Save(List<DeviceConfig> configs)
        {
            try{ ConfigStore.Save(configs);return true; } catch(Exception ex){ Info(ex.Message,"配置保存失败");return false; }
        }
        void Info(string s,string title){MessageBox.Show(this,s,title,MessageBoxButtons.OK,MessageBoxIcon.Information);}
        void ShowEvent(LogEntry entry)
        {
            if(entry==null) return;
            using(var dlg=new Form {Text=entry.Kind=="异常"?"通信错误详情":"事件详情",Font=Font,StartPosition=FormStartPosition.CenterParent,
                ClientSize=new Size(Palette.Px(640),Palette.Px(330)),MinimizeBox=false,ShowInTaskbar=false})
            {
                var details=new TextBox {Multiline=true,ReadOnly=true,WordWrap=true,ScrollBars=ScrollBars.Vertical,Dock=DockStyle.Fill,
                    BackColor=Color.White,Text=entry.FullText};
                var copy=new Button {Text="复制完整信息",Dock=DockStyle.Bottom,Height=Palette.Px(38)};
                copy.Click+=delegate {try {Clipboard.SetText(entry.FullText);copy.Text="已复制";} catch(System.Runtime.InteropServices.ExternalException){details.SelectAll();details.Focus();}};
                dlg.Controls.Add(details);dlg.Controls.Add(copy);dlg.ShowDialog(this);
            }
        }
        void WriteValue()
        {
            var h=MonitorHost(); if(h==null || points.CurrentRow==null) return;
            var pt=(PointConfig)points.CurrentRow.Tag; ushort value; if(!h.Memory.TryReadPoint(pt,out value))return;
            using(var dlg=new Form{Text=pt.IsAlarm?"写入报警 BOOL":"修改实时数值",Font=Font,AutoScaleMode=AutoScaleMode.None,ClientSize=new Size(Palette.Px(365),Palette.Px(170)),StartPosition=FormStartPosition.CenterParent,
                FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,ShowInTaskbar=false,BackColor=Color.White})
            {
                var address=AreaName(pt.Area)+" "+PointAddress(pt);
                var label=Palette.Label(pt.Name+"    ·    "+address,10.5f,Palette.Ink,true);
                Place(label,18,12,330,34);
                Func<ushort> selectedValue;
                if(pt.IsAlarm)
                {
                    var clear=new RadioButton { Text="False · 正常", Checked=value==0, AutoSize=false, ForeColor=Palette.Ink };
                    var active=new RadioButton { Text="True · 报警", Checked=value!=0, AutoSize=false, ForeColor=Palette.Ink };
                    Place(clear,22,54,150,36); Place(active,184,54,150,36);
                    dlg.Controls.AddRange(new Control[]{clear,active});
                    dlg.Shown+=delegate { if(active.Checked) active.Focus(); else clear.Focus(); };
                    selectedValue=delegate {return (ushort)(active.Checked?1:0);};
                }
                else
                {
                    var num=new NumericUpDown {Minimum=0,Maximum=(pt.Area=="COIL"||pt.Area=="DI")?1:65535, Value=value,Font=Palette.Font(12)};
                    Place(num,20,55,324,36); dlg.Controls.Add(num);
                    dlg.Shown+=delegate {num.Focus();num.Select(0,num.Text.Length);};
                    selectedValue=delegate {return (ushort)num.Value;};
                }
                var ok=Primary("写入",null);ok.DialogResult=DialogResult.OK;Place(ok,254,114,90,35);
                var cancel=Secondary("取消");cancel.DialogResult=DialogResult.Cancel;Place(cancel,156,114,86,35);
                dlg.Controls.AddRange(new Control[]{label,ok,cancel});dlg.AcceptButton=ok;dlg.CancelButton=cancel;
                if(dlg.ShowDialog(this)==DialogResult.OK)
                {
                    ushort next=selectedValue();
                    if(!h.Memory.TryWritePoint(pt,next)) { Info("请检查点位地址和数据类型。","写入失败");return; }
                    string display=pt.IsAlarm?(next!=0).ToString():next.ToString();
                    journal.Add(h.Config.Name,"仿真","本机写入 "+address+" = "+display); RefreshLive();
                }
            }
        }
    }
}
