using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Xml.Serialization;

namespace FieldSim
{
    public class PointConfig
    {
        public string Name, Area;
        public int Address, Value;
        public bool IsAlarm;
        public int Bit;
        public PointConfig() { }
        public PointConfig(string name, string area, int address, int value)
        {
            Name = name; Area = area; Address = address; Value = value;
        }
    }

    public class DeviceConfig
    {
        public string Id = Guid.NewGuid().ToString("N"), Name = "", Protocol = "Modbus TCP", BindIP = "127.0.0.1";
        public int Port = 502, UnitId = 1, FinsNode = 10, S7Slot = 2;
        internal string Endpoint { get { return Protocol == OpcDevice.Protocol ? OpcDevice.ProgId(Id) : BindIP + ":" + Port; } }
        public string AddressGroup = "";
        public bool OpcCatalogEnabled;
        public string AdapterId = "";
        public int PrefixLength;
        public List<PointConfig> Points = new List<PointConfig>();
        internal DeviceConfig CopyForImport()
        {
            var copy=(DeviceConfig)MemberwiseClone();
            copy.Points=new List<PointConfig>(Points);
            return copy;
        }
        public override string ToString() { return Name; }
    }

    internal static class ConfigStore
    {
        internal static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FieldSim");
        internal static readonly string FileName = Path.Combine(Folder, "devices.xml");
        static readonly XmlSerializer Serializer = new XmlSerializer(typeof(List<DeviceConfig>));

        internal static List<DeviceConfig> Load()
        {
            if (!File.Exists(FileName))
            {
                var pump = new DeviceConfig { Name = "循环水泵站" };
                pump.Points.Add(new PointConfig("出口压力（kPa）", "HR", 0, 235));
                pump.Points.Add(new PointConfig("频率设定（0.1 Hz）", "HR", 1, 500));
                pump.Points.Add(new PointConfig("水泵启停", "COIL", 0, 0));
                pump.Points.Add(new PointConfig("运行反馈", "DI", 0, 1));
                pump.Points.Add(new PointConfig("水泵过载报警", "COIL", 1, 0) { IsAlarm = true });
                var line = new DeviceConfig { Name = "输送线控制柜", Protocol = "FINS/TCP", Port = 9600 };
                line.Points.Add(new PointConfig("累计工件数", "DM", 100, 128));
                line.Points.Add(new PointConfig("速度设定", "DM", 101, 60));
                line.Points.Add(new PointConfig("运行状态字", "CIO", 0, 1));
                line.Points.Add(new PointConfig("输送线堵料报警", "DM", 102, 0) { IsAlarm = true, Bit = 3 });
                var initial = new List<DeviceConfig> { pump, line };
                Save(initial);
                return initial;
            }
            return ReadFile(FileName);
        }

        internal static List<DeviceConfig> ReadFile(string path)
        {
            List<DeviceConfig> devices;
            var settings=new System.Xml.XmlReaderSettings {
                DtdProcessing=System.Xml.DtdProcessing.Prohibit, XmlResolver=null
            };
            using (var file = System.Xml.XmlReader.Create(path,settings))
                devices = (List<DeviceConfig>)Serializer.Deserialize(file);
            Validate(devices);
            return devices;
        }

        static void Validate(IEnumerable<DeviceConfig> devices)
        {
            var ids = new HashSet<string>();
            foreach (var d in devices)
            {
                IPAddress ip;
                Guid adapter;
                if (d == null || String.IsNullOrWhiteSpace(d.Id) || !ids.Add(d.Id) || String.IsNullOrWhiteSpace(d.Name)
                    || (d.Protocol != "Modbus TCP" && d.Protocol != "FINS/TCP" && d.Protocol != S7Memory.Protocol && d.Protocol != OpcDevice.Protocol)
                    || (d.Protocol == S7Memory.Protocol && (d.S7Slot < 0 || d.S7Slot > 31))
                    || !IPAddress.TryParse(d.BindIP, out ip) || ip.AddressFamily != AddressFamily.InterNetwork
                    || (!String.IsNullOrEmpty(d.AdapterId) && (!Guid.TryParse(d.AdapterId,out adapter) || d.PrefixLength<0 || d.PrefixLength>32))
                    || d.Port < 1 || d.Port > 65535 || d.UnitId < 0 || d.UnitId > 255 || d.FinsNode < 1 || d.FinsNode > 254 || d.Points == null)
                    throw new InvalidDataException("设备配置无效，请检查名称、IPv4、端口及节点编号。");
                ValidatePoints(d.Protocol, d.Points);
            }
        }

        internal static void ValidatePoints(string protocol, IEnumerable<PointConfig> points)
        {
            if (points == null) throw new InvalidDataException("点位列表无效。");
            if (protocol == S7Memory.Protocol) { new S7Memory(points); return; }
            if (protocol == OpcDevice.Protocol)
            {
                var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var indexes = new HashSet<int>();
                foreach (var p in points)
                    if (p == null || String.IsNullOrWhiteSpace(p.Name) || !names.Add(p.Name) || p.Area != "ITEM" ||
                        !indexes.Add(p.Address) || p.Address < 0 || p.Bit != 0 || p.Value < 0 || p.Value > (p.IsAlarm ? 1 : 65535))
                        throw new InvalidDataException("OPC Item ID 必须填写且唯一，请检查初值和点位类型。");
                return;
            }
            if (protocol != "Modbus TCP" && protocol != "FINS/TCP") throw new InvalidDataException("未知设备协议。");
            if (points == null) throw new InvalidDataException("点位列表无效。");
            bool modbus = protocol == "Modbus TCP";
            var areas = modbus ? new[] { "COIL", "DI", "HR", "IR" } : new[] { "DM", "CIO", "WR", "HRF", "AR" };
            var whole = new Dictionary<string, PointConfig>();
            var bits = new HashSet<string>();
            var alarms = new List<PointConfig>();
            foreach (var p in points)
            {
                if (p == null || String.IsNullOrWhiteSpace(p.Name)) throw new InvalidDataException("请填写点位名称。");
                if (!areas.Contains(p.Area) || p.Address < 0 || p.Address > 65535)
                    throw new InvalidDataException(p.Name + " 的数据区或地址无效。");
                bool flag = p.IsAlarm || p.Area == "DI" || p.Area == "COIL";
                if (p.Value < 0 || p.Value > (flag ? 1 : 65535))
                    throw new InvalidDataException(p.Name + (flag ? " 的初值须为 0 或 1。" : " 的初值须在 0 至 65535 之间。"));
                if (p.IsAlarm && modbus && p.Area != "COIL") throw new InvalidDataException("Modbus 报警标志须使用线圈。");
                bool wordBit = p.IsAlarm && !modbus;
                if (p.Bit < 0 || p.Bit > (wordBit ? 15 : 0)) throw new InvalidDataException(p.Name + " 的位号无效。");
                string key = p.Area + "/" + p.Address;
                if (wordBit)
                {
                    if (!bits.Add(key + "." + p.Bit)) throw new InvalidDataException(p.Name + " 的报警位地址重复。");
                    alarms.Add(p);
                }
                else
                {
                    if (whole.ContainsKey(key)) throw new InvalidDataException(p.Name + " 的数据地址重复。");
                    whole.Add(key, p);
                }
            }
            foreach (var alarm in alarms)
            {
                PointConfig word;
                if (whole.TryGetValue(alarm.Area + "/" + alarm.Address, out word) && ((word.Value >> alarm.Bit) & 1) != alarm.Value)
                    throw new InvalidDataException(alarm.Name + " 的初值与「" + word.Name + "」的第 " + alarm.Bit + " 位不一致。");
            }
        }

        internal static void Save(List<DeviceConfig> devices)
        {
            Validate(devices);
            Directory.CreateDirectory(Folder);
            var temp = FileName + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    Serializer.Serialize(file, devices); file.Flush(true);
                }
                if (File.Exists(FileName)) File.Replace(temp, FileName, null);
                else File.Move(temp, FileName);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }

    internal sealed class DeviceMemory
    {
        readonly object gate = new object();
        readonly Dictionary<string, Dictionary<int, ushort>> memory = new Dictionary<string, Dictionary<int, ushort>>();
        internal readonly S7Memory S7;
        internal DeviceMemory(DeviceConfig cfg)
        {
            if (cfg.Protocol == S7Memory.Protocol) { S7 = new S7Memory(cfg.Points); return; }
            ConfigStore.ValidatePoints(cfg.Protocol, cfg.Points);
            foreach (var p in cfg.Points)
            {
                Dictionary<int, ushort> area;
                if (!memory.TryGetValue(p.Area, out area)) memory[p.Area] = area = new Dictionary<int, ushort>();
                if (p.IsAlarm && cfg.Protocol == "FINS/TCP")
                {
                    ushort previous;
                    area.TryGetValue(p.Address, out previous);
                    area[p.Address] = (ushort)(previous | (p.Value << p.Bit));
                }
                else area[p.Address] = (ushort)p.Value;
            }
        }
        public bool TryReadPoint(PointConfig point, out ushort value)
        {
            value = 0;
            if (S7 != null && point != null)
            {
                var bytes = new byte[point.IsAlarm ? 1 : 2];
                if (!S7.Transfer(point.Area, point.Address, point.IsAlarm ? point.Bit : -1, bytes, false)) return false;
                value = (ushort)(point.IsAlarm ? bytes[0] : bytes[0] * 256 + bytes[1]);
                return true;
            }
            ushort[] words;
            if (point == null || !TryRead(point.Area, point.Address, 1, out words)) return false;
            value = point.IsAlarm && point.Area != "COIL" && point.Area != "ITEM" ? (ushort)((words[0] >> point.Bit) & 1) : words[0];
            return true;
        }
        public bool TryWritePoint(PointConfig point, ushort value)
        {
            if (point == null || (point.IsAlarm && value > 1)) return false;
            if (S7 != null)
                return S7.Transfer(point.Area, point.Address, point.IsAlarm ? point.Bit : -1,
                    point.IsAlarm ? new[] { (byte)value } : new[] { (byte)(value >> 8), (byte)value }, true);
            if (point.IsAlarm && point.Area != "COIL" && point.Area != "ITEM")
                return TryWriteBits(point.Area, point.Address, point.Bit, new[] { value != 0 });
            return TryWrite(point.Area, point.Address, new[] { value });
        }
        internal string DescribeGap(string area,int start,int count)
        {
            string label=area=="HRF"?"HR":area;
            lock(gate)
            {
                Dictionary<int,ushort> data;
                memory.TryGetValue(area,out data);
                for(int address=start;address<start+count;address++)
                {
                    if(address>65535) return "请求越过地址上限 65535。请缩短读取或写入的范围。";
                    if(data!=null && data.ContainsKey(address)) continue;
                    string reason=data==null?"设备未配置 "+label+" 区。":"";
                    int referenceBase=area=="HR"?40001:area=="IR"?30001:area=="DI"?10001:0;
                    string hint="";
                    if(referenceBase>0 && data!=null && data.ContainsKey(referenceBase+address))
                        hint=" 设备已配置 "+label+" "+(referenceBase+address)+"，可能填入了五位寄存器编号。若它代表本次请求的点，请在 FieldSim 将地址改为 "+address+"。";
                    return reason+"首个未配置地址为 "+label+" "+address+"。"+hint+" 请核对存储区和起始偏移；批量请求覆盖的每个地址都需要配置。";
                }
                return "请核对请求的区域、起始地址和数量。";
            }
        }
        bool Resolve(string area, int start, int count, out Dictionary<int, ushort> data)
        {
            if (!memory.TryGetValue(area, out data) || start < 0 || count < 1 || count > 65536 - start) return false;
            for (int i = 0; i < count; i++) if (!data.ContainsKey(start + i)) return false;
            return true;
        }
        public bool TryRead(string area, int start, int count, out ushort[] values)
        {
            lock (gate)
            {
                Dictionary<int, ushort> data;
                values = null;
                if (!Resolve(area, start, count, out data)) return false;
                values = new ushort[count];
                for (int i = 0; i < count; i++) values[i] = data[start + i];
                return true;
            }
        }
        public bool TryWrite(string area, int start, ushort[] values)
        {
            lock (gate)
            {
                Dictionary<int, ushort> data;
                if (!Resolve(area, start, values.Length, out data)) return false;
                if ((area == "DI" || area == "COIL") && values.Any(v => v > 1)) return false;
                for (int i = 0; i < values.Length; i++) data[start + i] = values[i];
                return true;
            }
        }
        public bool TryWriteBits(string area, int word, int bit, bool[] values)
        {
            lock (gate)
            {
                Dictionary<int, ushort> data;
                if (bit < 0 || bit > 15 || values.Length < 1 || !Resolve(area, word, (bit + values.Length + 15) / 16, out data)) return false;
                for (int i = 0; i < values.Length; i++)
                {
                    int index = word + (bit + i) / 16, mask = 1 << ((bit + i) % 16);
                    data[index] = (ushort)(values[i] ? data[index] | mask : data[index] & ~mask);
                }
                return true;
            }
        }
    }
}
