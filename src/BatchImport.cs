using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;

namespace FieldSim
{
    internal sealed class ImportDevice
    {
        internal readonly DeviceConfig Config;
        internal readonly DeviceConfig Original;
        internal readonly string Source;
        internal string Group { get { return Config.AddressGroup ?? ""; } }
        string assignedGroup;
        internal void AssignGroup(string group)
        {
            if(assignedGroup!=null && !String.Equals(assignedGroup,group,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("同一设备指定了不同地址组。");
            Config.AddressGroup=assignedGroup=group;
        }
        internal int Skipped;
        internal string Warning="";
        internal int Added { get { return Config.Points.Count-(Original==null?0:Original.Points.Count); } }
        internal bool Changed { get { return Original==null || Added>0 || Original.AddressGroup!=Config.AddressGroup; } }
        readonly Dictionary<string,PointConfig> addresses=new Dictionary<string,PointConfig>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<PointConfig,string> locations=new Dictionary<PointConfig,string>();
        int nextItem;

        internal ImportDevice(DeviceConfig original,DeviceConfig incoming,string source)
        {
            Original=original;
            Source=source;
            Config=original==null ? incoming : original.CopyForImport();
            foreach(var point in Config.Points)
            {
                addresses.Add(Key(point),point);
                if(point.Area=="ITEM")nextItem=Math.Max(nextItem,point.Address+1);
            }
        }
        static string Key(PointConfig p)
        {
            if(p.Area=="ITEM")return p.Name;
            return p.Area+"/"+p.Address+(p.IsAlarm && p.Area!="COIL"?"."+p.Bit:"");
        }
        internal void Add(PointConfig point,string source)
        {
            PointConfig previous;
            if(addresses.TryGetValue(Key(point),out previous))
            {
                if(previous.Name!=point.Name || previous.Value!=point.Value || previous.IsAlarm!=point.IsAlarm)
                    throw new InvalidDataException("地址冲突，已配置“"+previous.Name+"”，请核对点名、类型和初值。");
                Skipped++;
                return;
            }
            if(point.Area=="ITEM")point.Address=nextItem++;
            addresses.Add(Key(point),point);
            locations.Add(point,source);
            Config.Points.Add(point);
        }
        internal string Location(PointConfig p)
        {
            string value;
            return locations.TryGetValue(p,out value)?value:Source;
        }
    }

    internal sealed class BatchImport
    {
        internal readonly List<ImportDevice> Devices=new List<ImportDevice>();
        internal readonly List<string> Errors=new List<string>();
        readonly Dictionary<string,ImportDevice> selected=new Dictionary<string,ImportDevice>(StringComparer.OrdinalIgnoreCase);
        readonly ILookup<string,DeviceConfig> current;
        readonly List<LanNetwork> networks;
        readonly HashSet<string> ids;
        int expanded;
        internal IEnumerable<ImportDevice> Changes { get { return Devices.Where(d=>d.Changed); } }
        internal string Summary
        {
            get { return String.Format("新增设备 {0} 台，补充设备 {1} 台，新增点位 {2} 个，跳过相同点位 {3} 个。",
                Devices.Count(d=>d.Original==null),Devices.Count(d=>d.Original!=null && d.Changed),
                Devices.Sum(d=>d.Added),Devices.Sum(d=>d.Skipped)); }
        }
        BatchImport(List<DeviceConfig> existing)
        {
            current=existing.ToLookup(d=>d.Name.Trim(),StringComparer.OrdinalIgnoreCase);
            ids=new HashSet<string>(existing.Select(d=>d.Id));
            networks=LanNetwork.All();
        }
        static int Number(string text,int low,int high,string field)
        {
            int value;
            if(!Int32.TryParse(text,NumberStyles.None,CultureInfo.InvariantCulture,out value) || value<low || value>high)
                throw new InvalidDataException(field+" 必须为 "+low+"～"+high+" 的整数。");
            return value;
        }
        static string Protocol(string value)
        {
            switch(value.ToUpperInvariant().Replace(" ","").Replace("/",""))
            {
                case "MODBUS": case "MODBUSTCP": return "Modbus TCP";
                case "FINS": case "FINSTCP": return "FINS/TCP";
                case "S7": case "西门子S7": case "SIEMENSS7": return S7Memory.Protocol;
                case "OPCDA": return OpcDevice.Protocol;
                default: throw new InvalidDataException("通信协议应为 Modbus TCP、FINS/TCP、Siemens S7 或 OPC DA。");
            }
        }
        static int Station(DeviceConfig d)
        {
            return d.Protocol=="Modbus TCP"?d.UnitId:d.Protocol=="FINS/TCP"?d.FinsNode:d.S7Slot;
        }
        static void CheckParameters(DeviceConfig d,ImportRow row)
        {
            if(row["通信协议"]!="" && Protocol(row["通信协议"])!=d.Protocol)
                throw new InvalidDataException("同名设备的通信协议不一致。");
            if(d.Protocol==OpcDevice.Protocol)
            {
                if(row["设备IP"]!="" || row["端口"]!="" || row["站号/节点/槽"]!="")
                    throw new InvalidDataException("OPC DA 请留空 IP、端口和站号。");
                return;
            }
            if((row["设备IP"]!="" && row["设备IP"]!=d.BindIP) ||
               (row["端口"]!="" && Number(row["端口"],1,65535,"端口")!=d.Port) ||
               (row["站号/节点/槽"]!="" && Number(row["站号/节点/槽"],0,255,"站号/节点/槽")!=Station(d)))
                throw new InvalidDataException("同名设备的 IP、端口或站号参数不一致，请改名或核对已有配置。");
        }
        static DeviceConfig NewDevice(ImportRow row)
        {
            string proto=Protocol(row["通信协议"]);
            var d=new DeviceConfig {Name=row["设备名称"],Protocol=proto};
            if(proto==OpcDevice.Protocol)return d;
            d.BindIP=row["设备IP"]==""?"127.0.0.1":row["设备IP"];
            IPAddress ip;
            if(!IPAddress.TryParse(d.BindIP,out ip) || ip.AddressFamily!=AddressFamily.InterNetwork || ip.ToString()!=d.BindIP ||
                (!ip.Equals(IPAddress.Any) && (ip.GetAddressBytes()[0]==0 || ip.GetAddressBytes()[0]>=224)))
                throw new InvalidDataException("设备 IP 无效，请填写 IPv4 地址。");
            d.Port=row["端口"]!=""?Number(row["端口"],1,65535,"端口"):proto=="Modbus TCP"?502:proto=="FINS/TCP"?9600:102;
            string station=row["站号/节点/槽"];
            if(station!="")
            {
                if(proto=="Modbus TCP")d.UnitId=Number(station,0,255,"站号");
                else if(proto=="FINS/TCP")d.FinsNode=Number(station,1,254,"节点");
                else d.S7Slot=Number(station,0,31,"CPU 插槽");
            }
            return d;
        }
        void SetAdapter(ImportDevice device)
        {
            var d=device.Config;
            if(d.Protocol==OpcDevice.Protocol)return;
            var ip=IPAddress.Parse(d.BindIP);
            if(IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any))return;
            if(networks.Any(n=>n.Address.Equals(ip)))return;
            var matches=networks.Where(n=>n.Usable(ip)).OrderByDescending(n=>n.Prefix).ToList();
            if(matches.Count==0 || matches.Select(n=>n.Id).Distinct().Count()>1)
            {
                device.Warning="请在启动前核对网卡和网段";
                return;
            }
            d.AdapterId=matches[0].Id;
            d.PrefixLength=matches[0].Prefix;
            device.Warning="启动时申请临时 IP（"+matches[0].Name+"）";
        }

        ImportDevice Select(string name,string source,Func<DeviceConfig> create)
        {
            if(String.IsNullOrWhiteSpace(name))throw new InvalidDataException("缺少设备名称。");
            ImportDevice result;
            if(selected.TryGetValue(name,out result))return result;
            var found=current[name].ToList();
            if(found.Count>1)throw new InvalidDataException("已有多台同名设备，请先区分名称。");
            var original=found.FirstOrDefault();
            var incoming=original??create();
            if(incoming==null)throw new InvalidDataException("找不到设备“"+name+"”，请在设备表中填写通信协议。");
            if(original==null && !ids.Add(incoming.Id))throw new InvalidDataException("设备标识与已有设备重复，请核对 XML 备份。");
            result=new ImportDevice(original,incoming,source);
            if(original==null)SetAdapter(result);
            selected.Add(name,result);
            Devices.Add(result);
            return result;
        }
        void Define(ImportRow row)
        {
            string name=row["设备名称"];
            var device=Select(name,row.Source,()=>row["通信协议"]==""?null:NewDevice(row));
            CheckParameters(device.Config,row);
            if(row["地址组"]!="")
            {
                device.AssignGroup(row["地址组"]);
            }
        }

        static PointConfig Point(DeviceConfig d,ImportRow row)
        {
            string name=row["点位名称"], area=row["存储区"].ToUpperInvariant(), address=row["地址"].ToUpperInvariant();
            if(name=="")throw new InvalidDataException("缺少点位名称。");
            string kind=row["点位类型"].Replace(" ","").ToUpperInvariant();
            bool alarm=kind=="报警BOOL" || kind=="报警" || kind=="BOOL" || kind=="BOOLEAN";
            if(!alarm && kind!="" && kind!="普通点" && kind!="普通" && kind!="WORD" && kind!="UINT16")
                throw new InvalidDataException("点位类型应为普通点或报警 BOOL。");
            var p=new PointConfig { IsAlarm=alarm };
            if(d.Protocol==OpcDevice.Protocol)
            {
                if((area!="" && area!="ITEM") || (address!="" && address!=name.ToUpperInvariant()))
                    throw new InvalidDataException("OPC DA 使用点位名称作为 Item ID，请留空存储区和地址。");
                p.Area="ITEM";
            }
            else if(d.Protocol==S7Memory.Protocol)
            {
                if(area=="" && address!="")area=address.StartsWith("DB")?"DB":address.Substring(0,1);
                if(!new[]{"DB","M","I","Q"}.Contains(area) || !S7Memory.Parse(area,address,alarm,out p))
                    throw new InvalidDataException("S7 地址与类型不匹配，例如 DB1.DBW0 或 DB1.DBX2.0。");
            }
            else
            {
                bool fins=d.Protocol=="FINS/TCP";
                if(fins && area=="HR")area="HRF";
                if(!fins && alarm && area=="")area="COIL";
                if(fins && area=="D")area="DM";
                if(fins && address.StartsWith("D") && (area=="" || area=="DM")){area="DM";address=address.Substring(1);}
                p.Area=area;
                var parts=address.Split('.');
                if(fins && alarm && row.NumericAddress)
                    throw new InvalidDataException("请将 FINS 位地址填为文本，如 '102.10，避免 Excel 丢失末尾 0。");
                if(parts.Length!=(fins && alarm?2:1))throw new InvalidDataException("请核对地址。FINS 报警使用字.位，例如 102.03。");
                p.Address=Number(parts[0],0,65535,"地址");
                if(parts.Length==2)p.Bit=Number(parts[1],0,15,"位号");
            }
            p.Name=name;
            string initial=row["初始值"].ToUpperInvariant();
            bool flag=alarm || area=="COIL" || area=="DI";
            if(flag && initial=="TRUE")initial="1";
            if(flag && initial=="FALSE")initial="0";
            p.Value=initial==""?0:Number(initial,0,flag?1:65535,"初始值");
            if(d.Protocol=="Modbus TCP" || d.Protocol=="FINS/TCP")ConfigStore.ValidatePoints(d.Protocol,new[]{p});
            return p;
        }
        void Attempt(string source,Action action)
        {
            try { action(); }
            catch(InvalidDataException ex) { Errors.Add(source+"　"+ex.Message); }
        }
        void ReadBackup(string path)
        {
            foreach(var d in ConfigStore.ReadFile(path))
            {
                string source=Path.GetFileName(path)+" / "+d.Name;
                Attempt(source,delegate {
                    var points=d.Points;
                    d.Points=new List<PointConfig>();
                    var device=Select(d.Name.Trim(),source,()=>d);
                    var target=device.Config;
                    if(target.Protocol!=d.Protocol || (target.Protocol!=OpcDevice.Protocol &&
                       (target.Endpoint!=d.Endpoint || Station(target)!=Station(d))))
                        throw new InvalidDataException("同名设备参数不一致，请核对备份。");
                    if(!String.IsNullOrEmpty(d.AddressGroup))device.AssignGroup(d.AddressGroup);
                    foreach(var p in points)device.Add(p,source);
                });
            }
        }
        void Process(List<ImportRow> rows)
        {
            foreach(var r in rows.Where(r=>r["通信协议"]!="" || !r.HasPoint))
                Attempt(r.Source+" "+r["设备名称"],()=>Define(r));
            var wanted=new HashSet<string>(rows.Where(r=>r.HasPoint && r["设备名称"]=="")
                .Select(r=>r["地址组"]).Where(g=>g!=""),StringComparer.OrdinalIgnoreCase);
            foreach(var old in current.SelectMany(g=>g).Where(d=>wanted.Contains(d.AddressGroup)))
                Attempt(old.Name,()=>Select(old.Name.Trim(),"已保存的地址组",()=>null));
            var groups=Devices.Where(d=>d.Group!="").ToLookup(d=>d.Group,StringComparer.OrdinalIgnoreCase);
            foreach(var row in rows.Where(r=>r.HasPoint))
            {
                if(Errors.Count>=100){Errors.Add("错误过多，请先修正以上记录。");return;}
                Attempt(row.Source,delegate {
                    string name=row["设备名称"], group=row["地址组"];
                    IEnumerable<ImportDevice> targets;
                    if(group!="" && name=="")
                    {
                        if(!groups.Contains(group))throw new InvalidDataException("找不到地址组“"+group+"”，请在设备表关联设备。");
                        targets=groups[group];
                    }
                    else
                    {
                        if(group!="" && row["通信协议"]=="")throw new InvalidDataException("地址行请在设备名称与地址组中选填一项。");
                        targets=new[]{Select(name,row.Source,()=>null)};
                    }
                    foreach(var device in targets)
                    {
                        if(++expanded>100000)throw new InvalidDataException("展开后超过 100000 个点位，请分批导入。");
                        Attempt(row.Source+" "+device.Config.Name,delegate {
                            CheckParameters(device.Config,row);
                            device.Add(Point(device.Config,row),row.Source);
                        });
                        if(Errors.Count>=100)break;
                    }
                });
                if(expanded>100000)return;
            }
            var all=current.SelectMany(g=>g).Concat(Changes.Where(d=>d.Original==null).Select(d=>d.Config))
                .Where(d=>d.Protocol!=OpcDevice.Protocol).ToList();
            var endpointCounts=all.GroupBy(d=>d.Endpoint).ToDictionary(g=>g.Key,g=>g.Count());
            var portCounts=all.GroupBy(d=>d.Port).ToDictionary(g=>g.Key,g=>g.Count());
            foreach(var device in Changes)
            {
                var d=device.Config;
                if(device.Original==null && d.Protocol!=OpcDevice.Protocol &&
                    (endpointCounts[d.Endpoint]>1 || (portCounts[d.Port]>1 && endpointCounts.ContainsKey("0.0.0.0:"+d.Port))))
                    device.Warning+=" 地址端口重叠，无法同时启动";
                try { ConfigStore.ValidatePoints(d.Protocol,d.Points); }
                catch(InvalidDataException ex)
                {
                    // Locate the first conflicting pair without revalidating every prefix.
                    int low=1,high=d.Points.Count;
                    while(low<high)
                    {
                        int mid=(low+high)/2;
                        try { ConfigStore.ValidatePoints(d.Protocol,d.Points.Take(mid));low=mid+1; }
                        catch(InvalidDataException) { high=mid; }
                    }
                    Errors.Add(device.Location(d.Points[low-1])+" "+d.Name+"　"+ex.Message);
                }
            }
        }
        internal static BatchImport Read(string[] paths,List<DeviceConfig> existing)
        {
            var batch=new BatchImport(existing);
            var rows=new List<ImportRow>();
            if(paths.Sum(path=>new FileInfo(path).Length)>32000000)throw new InvalidDataException("单次文件总大小超过 32 MB，请分批导入。");
            foreach(var path in paths)
            {
                try
                {
                    if(Path.GetExtension(path).Equals(".xml",StringComparison.OrdinalIgnoreCase))batch.ReadBackup(path);
                    else ImportTable.Read(path,rows);
                }
                catch(Exception ex){batch.Errors.Add(Path.GetFileName(path)+"　"+ex.GetBaseException().Message);}
            }
            if(batch.Errors.Count==0)batch.Process(rows);
            return batch;
        }
    }
}
