using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Net.Sockets;
using System.Windows.Forms;

namespace FieldSim
{
    internal sealed class MainForm : Form
    {
        readonly EventLog journal = new EventLog();
        readonly List<DeviceHost> hosts;
        readonly Panel rail = new Panel(), desk = new Panel();
        readonly RailButton[] nav = { new RailButton("设备总览","devices"),new RailButton("数据监视","monitor"),new RailButton("通信日志","logs") };
        readonly Label heading=Palette.Label("",21,Palette.Ink,true), sub=Palette.Label("",9.5f,Palette.Muted);
        readonly Label railFoot=Palette.Label("FieldSim    /    v1.0",9,Color.FromArgb(156,185,189));
        readonly Panel[] pages = { new Panel(),new Panel(),new Panel() };
        readonly FlatAction create=Primary("添加设备","plus");
        readonly Metric[] metrics = { new Metric("设备总数","devices",Palette.Teal,Palette.Mint),
            new Metric("运行中","monitor",Color.FromArgb(44,109,165),Color.FromArgb(232,241,251)),
            new Metric("客户端连接","link",Color.FromArgb(128,93,164),Color.FromArgb(242,236,248)) };
        readonly Card deviceCard=new Card(), recentCard=new Card(), pointCard=new Card(), logCard=new Card();
        readonly Label listTitle=Section("设备列表"), recentTitle=Section("最近动态"), pointsTitle=Section("实时数据点"), logsTitle=Section("事件记录");
        readonly Label noDevices=Palette.Label("暂无设备，点击右上角「添加设备」开始配置。",10,Palette.Muted);
        readonly Label emptyPoints=Palette.Label("此设备尚未配置数据点。",10,Palette.Muted);
        readonly Label monLabel=Palette.Label("选择设备",10,Palette.Muted), monStatus=Palette.Label("",9.5f,Palette.Muted);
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
            Text="FieldSim · 工业设备仿真器"; Font=Palette.Font(9.5f); BackColor=Palette.Paper;
            AutoScaleMode=AutoScaleMode.None; StartPosition=FormStartPosition.CenterScreen;
            MinimumSize=new Size(950,630); ClientSize=new Size(1170,730);
            Icon=System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            Sidebar();
            desk.BackColor=Palette.Paper; Controls.Add(desk);
            desk.Controls.AddRange(new Control[]{heading,sub,create});
            foreach(var p in pages) { p.BackColor=Palette.Paper; desk.Controls.Add(p); }
            create.Click+=delegate { Edit(null); };
            BuildOverview(); BuildMonitor(); BuildLog();
            journal.Add("工作台","系统","已载入 " + hosts.Count + " 台设备");
            ready=true; Navigate(0); ReloadDevices(null);
            timer.Tick+=delegate { RefreshLive(); }; timer.Start();
            Resize+=delegate { Arrange(); }; Arrange();
            FormClosed+=delegate { timer.Stop(); foreach(var h in hosts) h.Stop(); timer.Dispose(); };
        }
        static FlatAction Primary(string s,string icon) { return new FlatAction(s,Palette.Teal,Color.White,Color.Transparent,icon); }
        static FlatAction Secondary(string s) { return new FlatAction(s,Color.White,Palette.Muted,Palette.Line,null); }
        static Label Section(string s) { return Palette.Label(s,12,Palette.Ink,true); }
        void Sidebar()
        {
            rail.BackColor=Palette.Navy; Controls.Add(rail);
            var brand=new Label { Text="FieldSim", AutoSize=true, Font=new Font("Segoe UI",18,FontStyle.Bold),
                ForeColor=Color.White, BackColor=Color.Transparent, Location=new Point(60,33) };
            rail.Controls.Add(brand);
            var descriptor=Palette.Label("工业设备仿真器",9,Color.FromArgb(162,191,195));
            descriptor.SetBounds(24,77,150,21); rail.Controls.Add(descriptor);
            rail.Paint+=delegate(object s,PaintEventArgs e) {
                Palette.Round(e.Graphics,new Rectangle(22,34,33,33),8,Palette.Teal,Color.Transparent);
                Palette.Icon(e.Graphics,"logo",27,39,23,Color.White);
                using(var p=new Pen(Color.FromArgb(52,75,82))) {
                    e.Graphics.DrawLine(p,20,119,rail.Width-20,119); e.Graphics.DrawLine(p,20,rail.Height-57,rail.Width-20,rail.Height-57);
                }
            };
            for(int i=0;i<nav.Length;i++)
            {
                int dest=i; nav[i].SetBounds(12,144+49*i,163,42);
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
            devices.Col("endpoint","监听地址",149); devices.Col("count","点数",50);
            devices.Col("state","状态",90); devices.Col("edit","",52); devices.Col("run","",52);
            devices.Columns[0].DefaultCellStyle.Font=Palette.Font(9.5f,true);
            foreach(int i in new[]{5,6})
            {
                devices.Columns[i].DefaultCellStyle.ForeColor=Palette.Teal;
                devices.Columns[i].DefaultCellStyle.SelectionForeColor=Palette.Teal;
            }
            devices.RowTemplate.Height=47; devices.CellPainting+=PaintDeviceCell;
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
                recentTimes[i]=Palette.Label("",9,Palette.Muted); recentTimes[i].Font=new Font("Consolas",10);
                recentRows[i]=Palette.Label("",9.5f,Palette.Ink);
                recentCard.Controls.AddRange(new Control[]{recentTimes[i],recentRows[i]});
            }
        }
        void PaintDeviceCell(object sender,DataGridViewCellPaintingEventArgs e)
        {
            if(e.RowIndex<0 || (e.ColumnIndex!=1 && e.ColumnIndex!=4)) return;
            e.Paint(e.CellBounds, DataGridViewPaintParts.Background|DataGridViewPaintParts.SelectionBackground|DataGridViewPaintParts.Border);
            string s=Convert.ToString(e.FormattedValue); int x=e.CellBounds.X+8,y=e.CellBounds.Y+(e.CellBounds.Height-23)/2;
            bool status=e.ColumnIndex==4, active=s=="运行中", fins=s=="FINS/TCP";
            Color fill=status?(active?Palette.Mint:Color.FromArgb(238,241,242)):(fins?Color.FromArgb(237,235,248):Color.FromArgb(229,241,249));
            Color ink=status?(active?Palette.Teal:Palette.Muted):(fins?Color.FromArgb(96,78,148):Color.FromArgb(46,103,145));
            int w=Math.Min(e.CellBounds.Width-12,TextRenderer.MeasureText(s,e.CellStyle.Font).Width+(status?20:11));
            Palette.Round(e.Graphics,new Rectangle(x,y,w,23),status?11:4,fill,Color.Transparent);
            if(status) using(var b=new SolidBrush(ink)) e.Graphics.FillEllipse(b,x+8,y+9,6,6);
            Palette.Text(e.Graphics,s,e.CellStyle.Font,new Rectangle(x+(status?15:0),y,w-(status?16:0),23),ink,true);
            e.Handled=true;
        }
        void BuildMonitor()
        {
            pages[1].Controls.AddRange(new Control[]{monLabel,picker,monStatus,pointCard});
            picker.DropDownStyle=ComboBoxStyle.DropDownList; picker.Font=Palette.Font(10);
            picker.SelectedIndexChanged+=delegate { LoadPoints(); };
            pointCard.Controls.AddRange(new Control[]{pointsTitle,setValue,points,emptyPoints});
            points.Col("point","点位名称",160); points.Col("area","数据区",79); points.Col("addr","地址偏移",83);
            points.Col("initial","配置初值",83); points.Col("live","当前值",84);
            points.Columns[4].DefaultCellStyle.Font=Palette.Font(10,true); points.Columns[4].DefaultCellStyle.ForeColor=Palette.Teal;
            setValue.Click+=delegate { WriteValue(); };
            points.CellDoubleClick+=delegate(object s,DataGridViewCellEventArgs e){if(e.RowIndex>=0) WriteValue();};
        }
        void BuildLog()
        {
            pages[2].Controls.Add(logCard); logCard.Controls.AddRange(new Control[]{logsTitle,logs});
            logs.Col("time","本机时间",125); logs.Col("dev","设备",110); logs.Col("kind","类型",55); logs.Col("msg","事件详情",280);
            logs.RowTemplate.Height=37;
            logs.VirtualMode=true;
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
            int height=ClientSize.Height, width=ClientSize.Width;
            int rw=width<1050?166:188, pad=width<1050?20:28;
            rail.SetBounds(0,0,rw,height); desk.SetBounds(rw,0,width-rw,height);
            for(int i=0;i<nav.Length;i++) nav[i].Width=rw-24;
            railFoot.SetBounds(23,height-49,rw-32,32); rail.Invalidate();
            int w=desk.Width-2*pad, h=height-122;
            heading.SetBounds(pad,19,w-150,47); sub.SetBounds(pad+2,67,w-148,24);
            create.SetBounds(desk.Width-pad-116,32,116,39);
            foreach(var p in pages) p.SetBounds(pad,102,w,h);
            int gap=12, m=(w-gap*2)/3;
            for(int i=0;i<metrics.Length;i++) metrics[i].SetBounds(i*(m+gap),0,i==2?w-2*(m+gap):m,94);
            int recentH=151;
            deviceCard.SetBounds(0,110,w,h-110-recentH-14); recentCard.SetBounds(0,h-recentH,w,recentH);
            listTitle.SetBounds(17,9,180,35); remove.SetBounds(w-100,11,82,30);
            devices.SetBounds(1,54,w-2,deviceCard.Height-55); noDevices.SetBounds(20,93,w-40,36);
            recentTitle.SetBounds(17,8,200,33); more.SetBounds(w-100,10,82,29);
            for(int i=0;i<3;i++) { recentTimes[i].SetBounds(19,47+i*29,79,27); recentRows[i].SetBounds(103,47+i*29,w-121,27); }
            monLabel.SetBounds(0,0,72,30); picker.SetBounds(76,1,212,30); monStatus.SetBounds(308,0,w-314,30);
            pointCard.SetBounds(0,52,w,h-52); pointsTitle.SetBounds(17,9,196,36); setValue.SetBounds(w-108,12,90,31);
            points.SetBounds(1,55,w-2,pointCard.Height-56); emptyPoints.SetBounds(19,101,w-40,32);
            logCard.SetBounds(0,0,w,h); logsTitle.SetBounds(17,9,w-32,36); logs.SetBounds(1,55,w-2,h-56);
        }
        void Navigate(int dest)
        {
            page=dest;
            string[] titles={"设备总览","数据监视","通信日志"};
            string[] descriptions={"管理仿真设备、监听端口与连接状态。","查看设备点位的实时值，或手动写入仿真数据。","查看设备启停、客户端连接与读写记录，保留最近 500 条。"};
            heading.Text=titles[dest]; sub.Text=descriptions[dest]; create.Visible=dest==0;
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
                var d=h.Config; int index=devices.Rows.Add(d.Name,d.Protocol,d.BindIP+":"+d.Port,d.Points.Count,h.Running?"运行中":"已停止","配置",h.Running?"停止":"启动");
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
                int i=points.Rows.Add(pt.Name,AreaName(pt.Area),pt.Address,pt.Value,pt.Value);points.Rows[i].Tag=pt;
            }
            setValue.Enabled=points.Rows.Count>0; emptyPoints.Visible=points.Rows.Count==0;
            emptyPoints.Text=host==null?"先在设备总览中添加一台设备。":"此设备尚未配置数据点。"; emptyPoints.BringToFront();
            if(page==1) RefreshLive();
        }
        static string AreaName(string area) { return area=="HRF"?"HR":area; }
        void RefreshLive()
        {
            if(!ready) return;
            if(page==0)
            {
                metrics[0].Set(hosts.Count); metrics[1].Set(hosts.Count(h=>h.Running)); metrics[2].Set(hosts.Sum(h=>h.Connections));
                foreach(DataGridViewRow row in devices.Rows)
                {
                    var h=row.Tag as DeviceHost; if(h==null) continue;
                    string state=h.Running?"运行中":"已停止"; if(!Equals(row.Cells[4].Value,state)){row.Cells[4].Value=state;row.Cells[6].Value=h.Running?"停止":"启动";}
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
                    var pt=(PointConfig)row.Tag; ushort[] val;
                    if(h.Memory.TryRead(pt.Area,pt.Address,1,out val) && Convert.ToInt32(row.Cells[4].Value)!=val[0]) row.Cells[4].Value=(int)val[0];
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
        void Toggle(DeviceHost h)
        {
            try{ if(h.Running) h.Stop(); else h.Start(); }
            catch(SocketException ex)
            {
                string msg=ex.SocketErrorCode==SocketError.AddressAlreadyInUse?"该 IP 和端口已被占用。请换用空闲端口或另一块本机网卡的 IP。":
                    ex.SocketErrorCode==SocketError.AddressNotAvailable?"监听 IP 必须已分配给本机网卡。":ex.Message;
                journal.Add(h.Config.Name,"异常",msg); Info(msg,"设备启动失败");
            }
            catch(Exception ex){ journal.Add(h.Config.Name,"异常",ex.Message); Info(ex.Message,"设备启动失败"); }
            RefreshLive();
        }
        void Edit(DeviceHost host)
        {
            if(host!=null && host.Running){Info("请先停止这台设备，再修改通信参数和点位。","设备正在运行");return;}
            using(var ed=new DeviceEditor(host==null?null:host.Config))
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
        void RemoveDevice()
        {
            var h=SelectedHost(); if(h==null) return;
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
        void WriteValue()
        {
            var h=MonitorHost(); if(h==null || points.CurrentRow==null) return;
            var pt=(PointConfig)points.CurrentRow.Tag; ushort[] values; if(!h.Memory.TryRead(pt.Area,pt.Address,1,out values))return;
            using(var dlg=new Form{Text="修改实时数值",Font=Font,ClientSize=new Size(345,158),StartPosition=FormStartPosition.CenterParent,
                FormBorderStyle=FormBorderStyle.FixedDialog,MaximizeBox=false,MinimizeBox=false,ShowInTaskbar=false,BackColor=Color.White})
            {
                var label=Palette.Label(pt.Name+"    ·    "+AreaName(pt.Area)+" "+pt.Address,10,Palette.Ink,true);
                label.SetBounds(18,12,311,32);
                var num=new NumericUpDown {Minimum=0,Maximum=(pt.Area=="COIL"||pt.Area=="DI")?1:65535, Value=values[0],Font=Palette.Font(12)};
                num.SetBounds(20,52,304,33);var ok=Primary("写入",null);ok.DialogResult=DialogResult.OK;ok.SetBounds(238,108,86,32);
                var cancel=Secondary("取消");cancel.DialogResult=DialogResult.Cancel;cancel.SetBounds(144,108,82,32);
                dlg.Controls.AddRange(new Control[]{label,num,ok,cancel});dlg.AcceptButton=ok;dlg.CancelButton=cancel;
                dlg.Shown+=delegate {num.Focus();num.Select(0,num.Text.Length);};
                if(dlg.ShowDialog(this)==DialogResult.OK)
                {
                    h.Memory.TryWrite(pt.Area,pt.Address,new ushort[]{(ushort)num.Value});
                    journal.Add(h.Config.Name,"仿真","本机写入 "+AreaName(pt.Area)+" "+pt.Address+" = "+num.Value); RefreshLive();
                }
            }
        }
    }
}
