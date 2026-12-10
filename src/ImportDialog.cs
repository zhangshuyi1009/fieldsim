using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace FieldSim
{
    internal sealed class ImportDialog : Form
    {
        readonly List<DeviceConfig> existing;
        readonly HashSet<DeviceConfig> unavailable;
        readonly SimGrid devices=new SimGrid(), points=new SimGrid();
        readonly TextBox errors=new TextBox { Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,BackColor=Color.White,BorderStyle=BorderStyle.None };
        readonly Label result=Palette.Label("选择 Excel、CSV、TSV 或设备 XML 文件，可一次选择多个文件。",10.5f,Palette.Ink);
        readonly FlatAction choose=new FlatAction("选择文件",Palette.Teal,Color.White,Color.Transparent,null);
        readonly FlatAction confirm=new FlatAction("确认导入",Palette.Teal,Color.White,Color.Transparent,null);
        readonly FlatAction template=new FlatAction("保存 Excel 模板",Color.White,Palette.Ink,Palette.Line,null);
        readonly FlatAction cancel=new FlatAction("取消",Color.White,Palette.Ink,Palette.Line,null);
        readonly Label hint=Palette.Label("设备表每台一行。地址表填设备名称，或填地址组给多台设备分配相同点位。",10,Palette.Muted);
        readonly Label details=Palette.Label("选中设备可查看本次新增的点位。相同点位自动跳过。",10,Palette.Muted);
        internal BatchImport Batch {get;private set;}
        internal ImportDialog(List<DeviceConfig> existing,HashSet<DeviceConfig> unavailable)
        {
            this.existing=existing;
            this.unavailable=unavailable;
            Text="批量导入设备与地址表";
            Font=Palette.Font(10.5f);
            AutoScaleMode=AutoScaleMode.None;
            BackColor=Palette.Paper;
            StartPosition=FormStartPosition.CenterParent;
            ShowInTaskbar=false;
            MinimizeBox=false;
            var area=Screen.FromPoint(Cursor.Position).WorkingArea;
            MinimumSize=new Size(Math.Min(area.Width,Palette.Px(725)),Math.Min(area.Height,Palette.Px(490)));
            Size=new Size(Math.Min(area.Width,Palette.Px(990)),Math.Min(area.Height,Palette.Px(730)));
            Controls.AddRange(new Control[]{choose,template,confirm,cancel,hint,result,devices,details,points,errors});
            devices.Col("action","操作",80);devices.Col("device","设备名称",135);
            devices.Col("protocol","协议",115);devices.Col("endpoint","地址 / ProgID",165);
            devices.Col("added","新增",60);devices.Col("skipped","跳过",60);devices.Col("warning","地址组 / 提示",165);
            points.Col("name","点位名称",145);points.Col("type","类型",110);
            points.Col("area","存储区",85);points.Col("address","地址",125);
            points.Col("value","初值",80);points.Col("source","来源",255);
            points.VirtualMode=true;
            points.CellValueNeeded+=ShowPoint;
            devices.SelectionChanged+=delegate { RefreshPoints(); };
            errors.Visible=false;
            confirm.Enabled=false;
            cancel.DialogResult=DialogResult.Cancel;
            CancelButton=cancel;
            confirm.Click+=delegate { if(confirm.Enabled) DialogResult=DialogResult.OK; };
            template.Click+=delegate { SaveTemplate(); };
            choose.Click+=delegate {
                using(var picker=new OpenFileDialog { Title="选择设备和点位文件",Multiselect=true,
                    Filter="设备和点位文件|*.xlsx;*.csv;*.tsv;*.xml|Excel 工作簿|*.xlsx|分隔文本|*.csv;*.tsv|FieldSim 设备配置|*.xml" })
                    if(picker.ShowDialog(this)==DialogResult.OK) LoadFiles(picker.FileNames);
            };
            Resize+=delegate { Arrange(); };
            Arrange();
        }
        void Arrange()
        {
            int margin=Palette.Px(18), width=ClientSize.Width-2*margin;
            int top=Palette.Px(122),bottom=ClientSize.Height-Palette.Px(70);
            int middle=top+(bottom-top-Palette.Px(38))/2;
            choose.SetBounds(margin,margin,Palette.Px(110),Palette.Px(36));
            template.SetBounds(margin+Palette.Px(120),margin,Palette.Px(150),Palette.Px(36));
            hint.SetBounds(margin,Palette.Px(58),width,Palette.Px(28));
            result.SetBounds(margin,Palette.Px(86),width,Palette.Px(34));
            devices.SetBounds(margin,top,width,middle-top);
            details.SetBounds(margin,middle,width,Palette.Px(38));
            points.SetBounds(margin,middle+Palette.Px(38),width,bottom-middle-Palette.Px(38));
            errors.SetBounds(margin,top,width,bottom-top);
            cancel.SetBounds(margin+width-Palette.Px(216),bottom+Palette.Px(14),Palette.Px(90),Palette.Px(38));
            confirm.SetBounds(margin+width-Palette.Px(116),bottom+Palette.Px(14),Palette.Px(116),Palette.Px(38));
        }
        void SaveTemplate()
        {
            using(var save=new SaveFileDialog { Filter="Excel 工作簿|*.xlsx",FileName="FieldSim 批量导入模板.xlsx" })
            {
                if(save.ShowDialog(this)!=DialogResult.OK)return;
                try
                {
                    using(var source=typeof(ImportDialog).Assembly.GetManifestResourceStream("ImportTemplate.xlsx"))
                    using(var output=File.Create(save.FileName))source.CopyTo(output);
                }
                catch(Exception ex){MessageBox.Show(this,ex.Message,"模板保存失败");}
            }
        }
        async void LoadFiles(string[] paths)
        {
            choose.Enabled=false;
            confirm.Enabled=false;
            Batch=null;
            devices.Rows.Clear();
            points.RowCount=0;
            errors.Visible=false;
            result.Text="正在校验 "+paths.Length+" 个文件…";
            try
            {
                var plan=await Task.Run(()=>BatchImport.Read(paths,existing));
                if(IsDisposed || Disposing)return;
                Preview(plan);
            }
            catch(Exception ex)
            {
                if(!IsDisposed)ShowErrors(ex.GetBaseException().Message);
            }
            finally { if(!IsDisposed)choose.Enabled=true; }
        }
        void ShowErrors(string message)
        {
            result.ForeColor=Color.FromArgb(164,56,41);
            result.Text="导入未执行。请修正以下问题后重新选择文件。";
            errors.Text=message;
            errors.Visible=true;
            errors.BringToFront();
            confirm.Enabled=false;
        }
        void Preview(BatchImport plan)
        {
            foreach(var d in plan.Changes)
                if(d.Original!=null && unavailable.Contains(d.Original))
                    plan.Errors.Add(d.Config.Name+" 正在运行或切换状态，请先停止该设备。");
            if(plan.Errors.Count>0){ShowErrors(String.Join("\r\n",plan.Errors));return;}
            Batch=plan;
            result.ForeColor=Palette.Ink;
            result.Text=plan.Summary;
            foreach(var d in plan.Devices)
            {
                int row=devices.Rows.Add(d.Original==null?"新建":d.Added>0?"补充":d.Changed?"分组":"跳过",d.Config.Name,d.Config.Protocol,
                    d.Config.Endpoint,d.Added,d.Skipped,(d.Group+" "+d.Warning).Trim());
                devices.Rows[row].Tag=d;
                if(d.Warning!="")devices.Rows[row].Cells[6].Style.ForeColor=Color.FromArgb(160,68,22);
            }
            confirm.Enabled=plan.Changes.Any();
            RefreshPoints();
        }
        ImportDevice Selected {get {return devices.CurrentRow==null?null:devices.CurrentRow.Tag as ImportDevice;}}
        void RefreshPoints()
        {
            points.RowCount=Selected==null?0:Selected.Added;
            points.Invalidate();
        }
        void ShowPoint(object sender,DataGridViewCellValueEventArgs e)
        {
            var d=Selected;
            if(d==null || e.RowIndex<0 || e.RowIndex>=d.Added)return;
            var p=d.Config.Points[d.Config.Points.Count-d.Added+e.RowIndex];
            switch(e.ColumnIndex)
            {
                case 0:e.Value=p.Name;break;
                case 1:e.Value=p.IsAlarm?"报警 BOOL":"普通点";break;
                case 2:e.Value=p.Area=="HRF"?"HR":p.Area;break;
                case 3:e.Value=MainForm.PointAddress(p);break;
                case 4:e.Value=p.IsAlarm?(p.Value!=0).ToString():p.Value.ToString();break;
                case 5:e.Value=d.Location(p);break;
            }
        }
    }
}
