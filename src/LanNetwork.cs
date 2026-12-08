using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;

namespace FieldSim
{
    internal sealed class LanNetwork
    {
        public string Name { get; private set; }
        public string Id { get; private set; }
        public IPAddress Address { get; private set; }
        public int Prefix { get; private set; }

        internal LanNetwork(string name, string id, IPAddress address, int prefix)
        {
            Name = name;
            Id = new Guid(id).ToString("D");
            Address = address;
            Prefix = prefix;
        }

        public static List<LanNetwork> All()
        {
            var result = new List<LanNetwork>();
            var routed = new HashSet<string>();
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                Guid id;
                if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback
                    || !Guid.TryParse(nic.Id, out id)) continue;
                try
                {
                    var properties=nic.GetIPProperties();
                    if(properties.GatewayAddresses.Any(g=>ValidV4(g.Address))) routed.Add(id.ToString("D"));
                    foreach (var entry in properties.UnicastAddresses)
                    {
                        if (!ValidV4(entry.Address) || entry.DuplicateAddressDetectionState != DuplicateAddressDetectionState.Preferred) continue;
                        uint mask = Number(entry.IPv4Mask);
                        int prefix = 0;
                        while ((mask & 0x80000000) != 0) { prefix++; mask <<= 1; }
                        if (mask == 0) result.Add(new LanNetwork(nic.Name, nic.Id, entry.Address, prefix));
                    }
                }
                catch (NetworkInformationException) { } // Adapter was disconnected during enumeration.
            }
            return result.OrderByDescending(n=>routed.Contains(n.Id)).ThenBy(n => n.Name).ThenBy(n => Number(n.Address)).ToList();
        }

        static uint Number(IPAddress ip)
        {
            var bytes = ip.GetAddressBytes();
            return (uint)bytes[0] << 24 | (uint)bytes[1] << 16 | (uint)bytes[2] << 8 | bytes[3];
        }
        static IPAddress FromNumber(ulong n)
        {
            return new IPAddress(new[] { (byte)(n >> 24), (byte)(n >> 16), (byte)(n >> 8), (byte)n });
        }
        static bool ValidV4(IPAddress ip)
        {
            if (ip == null || ip.AddressFamily != AddressFamily.InterNetwork) return false;
            int first = ip.GetAddressBytes()[0];
            return first > 0 && first < 224 && first != 127;
        }
        uint Mask { get { return Prefix == 0 ? 0u : UInt32.MaxValue << (32 - Prefix); } }
        public bool Contains(IPAddress ip)
        {
            return ip != null && ip.AddressFamily == AddressFamily.InterNetwork && (Number(ip) & Mask) == (Number(Address) & Mask);
        }
        public bool Usable(IPAddress ip)
        {
            if (!ValidV4(ip) || !Contains(ip)) return false;
            uint host = Number(ip) & ~Mask;
            return Prefix >= 31 || (host != 0 && host != ~Mask);
        }
        public string Suggest(IEnumerable<IPAddress> configured = null)
        {
            var assigned = configured==null ? new HashSet<IPAddress>() : new HashSet<IPAddress>(configured);
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                try
                {
                    var props = nic.GetIPProperties();
                    foreach (var entry in props.UnicastAddresses) assigned.Add(entry.Address);
                    foreach (var entry in props.GatewayAddresses) assigned.Add(entry.Address);
                    foreach (var ip in props.DhcpServerAddresses) assigned.Add(ip);
                    foreach (var ip in props.DnsAddresses) assigned.Add(ip);
                }
                catch (NetworkInformationException) { }
            }
            assigned.Add(Address);
            ulong network = Number(Address) & Mask;
            ulong capacity = (ulong)(~Mask) + 1;
            ulong next = ((ulong)Number(Address) - network + 1) % capacity;
            // First usable address following the selected address; never probe the network.
            // Skip entire reserved first octets on networks broader than /8.
            for (ulong visited = 0; visited < capacity;)
            {
                ulong candidate = network + next;
                var ip = FromNumber(candidate);
                if (Usable(ip) && !assigned.Contains(ip)) return ip.ToString();
                ulong skip = ValidV4(ip) ? 1 : Math.Min(0x1000000UL - (candidate & 0xffffffUL), capacity - next);
                next = (next + skip) % capacity;
                visited += skip;
            }
            return String.Empty;
        }
        public override string ToString() { return Name + "  ·  " + Address + "/" + Prefix; }
    }

    // One shared, process-local lease per NIC/address, even when several ports use it.
    internal sealed class AliasLease : IDisposable
    {
        sealed class Shared
        {
            internal readonly string Adapter;
            internal Shared(string adapter) { Adapter=adapter; }
            internal int References;
            internal EventWaitHandle Stop;
            internal Process Helper;
        }
        static readonly ConcurrentDictionary<string, Shared> Active = new ConcurrentDictionary<string, Shared>();
        readonly string key;
        Shared state;
        public bool Created { get; private set; }
        private AliasLease(string key, Shared state)
        {
            this.key = key; this.state = state; Created = state.Helper != null;
        }
        public static AliasLease Acquire(LanNetwork nic, IPAddress deviceIP)
        {
            if (nic == null || !nic.Usable(deviceIP)) throw new InvalidOperationException("设备 IP 必须是所选网卡子网内可用的 IPv4 地址。");
            string key = deviceIP.ToString();
            for (;;)
            {
                var shared = Active.GetOrAdd(key, delegate { return new Shared(nic.Id); });
                lock (shared)
                {
                    Shared current;
                    if (!Active.TryGetValue(key, out current) || shared != current) continue;
                    if(shared.Adapter!=nic.Id) throw new InvalidOperationException("其他设备已在另一张网卡上使用此 IP。");
                    if (shared.References == 0)
                    {
                        try
                        {
                            var selected = LanNetwork.All().FirstOrDefault(n => n.Id == nic.Id && n.Prefix == nic.Prefix && n.Usable(deviceIP));
                            if (selected == null) throw new InvalidOperationException("网卡已断开，或设备 IP 已不在所选网卡的子网中。");
                            if (!AliasHelper.IsAssigned(nic.Id, deviceIP)) Launch(nic, deviceIP, shared);
                        }
                        catch { Active.TryRemove(key, out current); throw; }
                    }
                    else if (shared.Helper != null && shared.Helper.HasExited)
                        throw new InvalidOperationException("临时 IP 管理进程已退出，请先停止使用该地址的所有设备再启动。");
                    shared.References++;
                    return new AliasLease(key, shared);
                }
            }
        }

        internal static EventWaitHandle Event(string name)
        {
            var security = new EventWaitHandleSecurity();
            using (var identity = WindowsIdentity.GetCurrent())
                security.AddAccessRule(new EventWaitHandleAccessRule(identity.User, EventWaitHandleRights.FullControl, AccessControlType.Allow));
            security.AddAccessRule(new EventWaitHandleAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                EventWaitHandleRights.Modify | EventWaitHandleRights.Synchronize, AccessControlType.Allow));
            bool created;
            var handle = new EventWaitHandle(false, EventResetMode.ManualReset, name, out created, security);
            if (created) return handle;
            handle.Close();
            throw new InvalidOperationException("创建辅助进程通信通道失败，请重试。");
        }
        static void Launch(LanNetwork nic, IPAddress ip, Shared shared)
        {
            string nonce = Guid.NewGuid().ToString("N"), prefix = AliasHelper.EventPrefix(nonce);
            using (var parent = Process.GetCurrentProcess())
            using (var ready = Event(prefix + ".Ready"))
            {
                var stop = Event(prefix + ".Stop");
                Process helper = null;
                try
                {
                    string args = String.Format(CultureInfo.InvariantCulture, "--lan-helper {0} {1} {2} {3} {4} {5}",
                        nic.Id, ip, parent.Id, parent.StartTime.ToUniversalTime().Ticks, nonce, nic.Prefix);
                    var start = new ProcessStartInfo(typeof(AliasLease).Assembly.Location, args);
                    start.UseShellExecute = true;
                    start.Verb = "runas";
                    start.WindowStyle = ProcessWindowStyle.Hidden;
                    helper = Process.Start(start);
                    var elapsed = Stopwatch.StartNew();
                    while (!ready.WaitOne(100))
                    {
                        if (helper.HasExited)
                        {
                            if (helper.ExitCode == AliasHelper.Existing) return;
                            throw AliasHelper.Failure(helper.ExitCode);
                        }
                        if (elapsed.ElapsedMilliseconds >= 20000)
                            throw new TimeoutException("等待 Windows 确认设备 IP 超时，请检查网卡连接。");
                    }
                    shared.Helper = helper;
                    shared.Stop = stop;
                    helper = null;
                    stop = null;
                }
                catch (Win32Exception e)
                {
                    if (e.NativeErrorCode == 1223) throw new InvalidOperationException("已取消 Windows 授权，设备未启动。");
                    throw;
                }
                finally
                {
                    if (stop != null) { stop.Set(); stop.Dispose(); }
                    if (helper != null) helper.Dispose();
                }
            }
        }
        public void Dispose()
        {
            var shared = Interlocked.Exchange(ref state, null);
            if (shared == null) return;
            lock (shared)
            {
                if (--shared.References != 0) return;
                try
                {
                    if (shared.Helper == null) return;
                    using (shared.Stop)
                    using (shared.Helper)
                    {
                        shared.Stop.Set();
                        if (!shared.Helper.WaitForExit(5000)) throw new TimeoutException("临时 IP 正在释放，请稍后再启动。");
                        if (shared.Helper.ExitCode != 0) throw AliasHelper.Failure(shared.Helper.ExitCode);
                    }
                }
                finally { Shared removed; Active.TryRemove(key, out removed); }
            }
        }
    }

    internal static class AliasHelper
    {
        internal const int Existing = 71001;
        const int WrongAdapter = 71002, NotReady = 71003, Missing = 71004, InUse = 71005;
        internal static string EventPrefix(string nonce) { return @"Local\FieldSim.Lan." + nonce; }
        internal static Exception Failure(int code)
        {
            switch (code)
            {
                case WrongAdapter: return new InvalidOperationException("设备 IP 已分配给本机的另一张网卡。");
                case NotReady: return new InvalidOperationException("网卡地址尚未就绪，请检查网线、Wi-Fi 和 IP 地址状态。");
                case Missing: return new InvalidOperationException("所选网卡或子网已变更，请重新选择网卡。");
                case InUse: return new InvalidOperationException("Windows 检测到 IP 冲突，请为设备选择空闲地址。");
                default: return new InvalidOperationException("Windows 临时 IP 操作失败 (" + code + ")。" + new Win32Exception(code).Message);
            }
        }
        internal static bool IsAssigned(string id, IPAddress ip)
        {
            bool found = false;
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                foreach (var entry in nic.GetIPProperties().UnicastAddresses)
                {
                    if (!ip.Equals(entry.Address)) continue;
                    Guid actual;
                    if (!Guid.TryParse(nic.Id, out actual) || actual != new Guid(id)) throw new Win32Exception(WrongAdapter, Failure(WrongAdapter).Message);
                    if (entry.DuplicateAddressDetectionState != DuplicateAddressDetectionState.Preferred)
                    {
                        int code = entry.DuplicateAddressDetectionState == DuplicateAddressDetectionState.Duplicate ? InUse : NotReady;
                        throw new Win32Exception(code, Failure(code).Message);
                    }
                    found = true;
                }
            }
            return found;
        }

        // Explicit Windows SDK layout for MIB_UNICASTIPADDRESS_ROW; SOCKADDR_INET is 28 bytes.
        [StructLayout(LayoutKind.Explicit, Size=80)]
        internal struct Row
        {
            [FieldOffset(0)] internal ushort Family;
            [FieldOffset(4)] internal uint IPv4;
            [FieldOffset(32)] internal ulong Luid;
            [FieldOffset(44)] internal int PrefixOrigin;
            [FieldOffset(48)] internal int SuffixOrigin;
            [FieldOffset(52)] internal uint ValidLifetime;
            [FieldOffset(56)] internal uint PreferredLifetime;
            [FieldOffset(60)] internal byte Prefix;
            [FieldOffset(61)] internal byte SkipAsSource;
            [FieldOffset(64)] internal int DadState;
            [FieldOffset(72)] internal long Created;
        }
        [DllImport("iphlpapi.dll")] static extern void InitializeUnicastIpAddressEntry(out Row row);
        [DllImport("iphlpapi.dll")] static extern int ConvertInterfaceGuidToLuid(ref Guid guid, out ulong luid);
        [DllImport("iphlpapi.dll")] static extern int CreateUnicastIpAddressEntry(ref Row row);
        [DllImport("iphlpapi.dll")] internal static extern int GetUnicastIpAddressEntry(ref Row row);
        [DllImport("iphlpapi.dll")] static extern int DeleteUnicastIpAddressEntry(ref Row row);

        internal static Row MakeRow(Guid id, IPAddress ip, int prefix)
        {
            Row row;
            InitializeUnicastIpAddressEntry(out row);
            int status = ConvertInterfaceGuidToLuid(ref id, out row.Luid);
            if (status != 0) throw new Win32Exception(status);
            row.Family = 2;
            row.IPv4 = BitConverter.ToUInt32(ip.GetAddressBytes(), 0);
            row.Prefix = (byte)prefix;
            row.SkipAsSource = 1;
            row.PrefixOrigin = row.SuffixOrigin = 1;
            return row;
        }

        public static int Run(string[] args)
        {
            int pid, requestedPrefix;
            long ticks;
            Guid id, nonce;
            IPAddress ip;
            if (args == null || args.Length != 7 || args[0] != "--lan-helper" || !Guid.TryParseExact(args[1], "D", out id)
                || !IPAddress.TryParse(args[2], out ip) || ip.AddressFamily != AddressFamily.InterNetwork || args[2] != ip.ToString()
                || !Int32.TryParse(args[3], out pid) || !Int64.TryParse(args[4], out ticks)
                || !Guid.TryParseExact(args[5], "N", out nonce) || !Int32.TryParse(args[6], out requestedPrefix)
                || requestedPrefix < 0 || requestedPrefix > 32) return 87;
            string prefix = EventPrefix(nonce.ToString("N"));
            try
            {
                using (var parent = Process.GetProcessById(pid))
                using (var current = Process.GetCurrentProcess())
                {
                    if (parent.Id == current.Id || parent.StartTime.ToUniversalTime().Ticks != ticks || parent.SessionId != current.SessionId
                        || !String.Equals(parent.MainModule.FileName, current.MainModule.FileName, StringComparison.OrdinalIgnoreCase)) return 5;
                    using (var stop = EventWaitHandle.OpenExisting(prefix + ".Stop", EventWaitHandleRights.Synchronize))
                    using (var ready = EventWaitHandle.OpenExisting(prefix + ".Ready", EventWaitHandleRights.Modify))
                    {
                        if (stop.WaitOne(0) || parent.HasExited) return 1223;
                        var nic = LanNetwork.All().FirstOrDefault(n => n.Id == id.ToString("D") && n.Prefix == requestedPrefix && n.Usable(ip));
                        if (nic == null) return Missing;
                        if (IsAssigned(nic.Id, ip)) return Existing;
                        return OwnAddress(nic, ip, ready, stop, parent);
                    }
                }
            }
            catch (Win32Exception e) { return e.NativeErrorCode; }
            catch (UnauthorizedAccessException) { return 5; }
            catch (Exception) { return 87; }
        }

        static int OwnAddress(LanNetwork nic, IPAddress ip, EventWaitHandle ready, EventWaitHandle stop, Process parent)
        {
            var key = MakeRow(new Guid(nic.Id), ip, nic.Prefix);
            int result = CreateUnicastIpAddressEntry(ref key);
            if (result == 5010 && IsAssigned(nic.Id, ip)) return Existing;
            if (result != 0) return result;
            // Keep the kernel generation stamp so removal never touches a replacement row.
            var row = key;
            long? generation = null;
            try
            {
                var elapsed = Stopwatch.StartNew();
                for (;;)
                {
                    result = GetUnicastIpAddressEntry(ref row);
                    if (result != 0) break;
                    if (!generation.HasValue) generation = row.Created;
                    if (row.Created != generation || row.SkipAsSource != 1) { result = Missing; break; }
                    if (row.DadState == 4)
                    {
                        if (!parent.HasExited && !stop.WaitOne(0)) ready.Set();
                        while (!stop.WaitOne(250) && !parent.HasExited) { }
                        break;
                    }
                    if (row.DadState != 1) { result = row.DadState == 2 ? InUse : NotReady; break; }
                    if (elapsed.ElapsedMilliseconds >= 15000) { result = NotReady; break; }
                    if (stop.WaitOne(200) || parent.HasExited) { result = 1223; break; }
                }
            }
            finally
            {
                var current = key;
                int lookup = GetUnicastIpAddressEntry(ref current);
                if (lookup == 0 && generation.HasValue && current.Created == generation && current.SkipAsSource == 1)
                {
                    int deleted = DeleteUnicastIpAddressEntry(ref current);
                    if (deleted != 0 && deleted != 1168) result = deleted;
                }
                else if (lookup != 0 && lookup != 1168) result = lookup;
            }
            return result;
        }
    }
}
