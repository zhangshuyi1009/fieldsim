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
        public PointConfig() { }
        public PointConfig(string name, string area, int address, int value)
        {
            Name = name; Area = area; Address = address; Value = value;
        }
    }

    public class DeviceConfig
    {
        public string Id = Guid.NewGuid().ToString("N"), Name = "", Protocol = "Modbus TCP", BindIP = "127.0.0.1";
        public int Port = 502, UnitId = 1, FinsNode = 10;
        public string AdapterId = "";
        public int PrefixLength;
        public List<PointConfig> Points = new List<PointConfig>();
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
                var line = new DeviceConfig { Name = "输送线控制柜", Protocol = "FINS/TCP", Port = 9600 };
                line.Points.Add(new PointConfig("累计工件数", "DM", 100, 128));
                line.Points.Add(new PointConfig("速度设定", "DM", 101, 60));
                line.Points.Add(new PointConfig("运行状态字", "CIO", 0, 1));
                var initial = new List<DeviceConfig> { pump, line };
                Save(initial);
                return initial;
            }
            List<DeviceConfig> devices;
            using (var file = File.OpenRead(FileName))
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
                    || (d.Protocol != "Modbus TCP" && d.Protocol != "FINS/TCP")
                    || !IPAddress.TryParse(d.BindIP, out ip) || ip.AddressFamily != AddressFamily.InterNetwork
                    || (!String.IsNullOrEmpty(d.AdapterId) && (!Guid.TryParse(d.AdapterId,out adapter) || d.PrefixLength<0 || d.PrefixLength>32))
                    || d.Port < 1 || d.Port > 65535 || d.UnitId < 0 || d.UnitId > 255 || d.FinsNode < 1 || d.FinsNode > 254 || d.Points == null)
                    throw new InvalidDataException("设备配置无效，请检查名称、IPv4、端口及节点编号。");
                var seen = new HashSet<string>();
                var areas = d.Protocol == "Modbus TCP" ? new[] { "COIL", "DI", "HR", "IR" } : new[] { "DM", "CIO", "WR", "HRF", "AR" };
                foreach (var p in d.Points)
                    if (p == null || !areas.Contains(p.Area) || String.IsNullOrWhiteSpace(p.Name) || p.Address < 0 || p.Address > 65535
                        || p.Value < 0 || p.Value > ((p.Area == "DI" || p.Area == "COIL") ? 1 : 65535) || !seen.Add(p.Area + "/" + p.Address))
                        throw new InvalidDataException("数据点的名称、区域、地址或初值无效，或存在重复地址。");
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
        internal DeviceMemory(DeviceConfig cfg)
        {
            foreach (var p in cfg.Points)
            {
                Dictionary<int, ushort> area;
                if (!memory.TryGetValue(p.Area, out area)) memory[p.Area] = area = new Dictionary<int, ushort>();
                area.Add(p.Address, (ushort)p.Value);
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
