using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;

namespace FieldSim
{
    internal sealed class LogEntry
    {
        internal DateTime Time;
        internal string Device, Kind, Message;
        internal long Sequence;
        internal string FullText { get { return Time.ToString("yyyy-MM-dd HH:mm:ss.fff")+" · "+Device+" · "+Kind+"\r\n"+Message; } }
    }
    internal sealed class EventLog
    {
        readonly Queue<LogEntry> entries = new Queue<LogEntry>();
        long sequence;
        LogEntry lastError;
        internal LogEntry LastError { get { lock(entries) return lastError; } }
        internal long Version { get { lock (entries) return sequence; } }
        internal void Add(string device, string kind, string message)
        {
            lock (entries)
            {
                var entry=new LogEntry { Time = DateTime.Now, Device = device, Kind = kind, Message = message, Sequence = ++sequence };
                entries.Enqueue(entry);
                if(kind=="异常") lastError=entry;
                if (entries.Count > 500) entries.Dequeue();
            }
        }
        internal List<LogEntry> Recent(int limit)
        {
            lock (entries) return entries.Reverse().Take(limit).ToList();
        }
    }
    internal sealed class DeviceHost
    {
        readonly object gate = new object();
        readonly HashSet<TcpClient> clients = new HashSet<TcpClient>();
        readonly EventLog journal;
        TcpListener listener;
        OpcDevice opc;
        AliasLease addressLease;
        int generation;
        bool preparing, closed;
        internal readonly DeviceConfig Config;
        internal readonly DeviceMemory Memory;
        internal bool Running { get { lock (gate) return listener != null || opc != null; } }
        internal int Connections { get { lock (gate) return opc == null ? clients.Count : opc.Connections; } }
        internal DeviceHost(DeviceConfig cfg, EventLog journal)
        {
            Config = cfg; Memory = new DeviceMemory(cfg); this.journal = journal;
        }
        internal void Start()
        {
            int attempt;
            lock (gate)
            {
                if (closed || opc != null || listener != null || preparing) return;
                preparing=true; attempt=++generation;
            }
            AliasLease lease=null;
            try
            {
                if(Config.Protocol==OpcDevice.Protocol)
                {
                    var starting=new OpcDevice(Config,Memory,journal);
                    try {
                        starting.Start();
                        lock(gate)if(attempt==generation){opc=starting;starting=null;}
                    } finally { if(starting!=null)starting.Dispose(); }
                    return;
                }
                IPAddress ip=IPAddress.Parse(Config.BindIP);
                if (!IPAddress.IsLoopback(ip) && !ip.Equals(IPAddress.Any))
                {
                    var networks=LanNetwork.All();
                    LanNetwork nic;
                    if(String.IsNullOrEmpty(Config.AdapterId))
                        nic=networks.FirstOrDefault(n=>n.Address.Equals(ip));
                    else
                    {
                        var id=new Guid(Config.AdapterId).ToString("D");
                        nic=networks.Where(n=>n.Id==id && n.Usable(ip))
                            .OrderByDescending(n=>n.Prefix==Config.PrefixLength).ThenByDescending(n=>n.Prefix).FirstOrDefault();
                        if(nic==null) throw new InvalidOperationException("所选网卡当前不可用，或设备 IP 已不在其子网内。请检查网卡连接和配置。");
                    }
                    if(nic!=null) lease=AliasLease.Acquire(nic,ip);
                }
                lock(gate)
                {
                    if(attempt!=generation) return;
                    var server=new TcpListener(ip,Config.Port);
                    try
                    {
                        server.ExclusiveAddressUse=true; server.Start(32); listener=server;
                        new Thread(new ThreadStart(delegate { Accept(server); })) { IsBackground = true }.Start();
                        addressLease=lease; lease=null;
                        journal.Add(Config.Name,"设备","开始监听 "+ip+":"+Config.Port+(addressLease!=null && addressLease.Created?"（临时设备 IP）":""));
                    }
                    catch { server.Stop(); listener=null; throw; }
                }
            }
            finally
            {
                lock(gate) if(attempt==generation) preparing=false;
                if(lease!=null) lease.Dispose();
            }
        }
        void Accept(TcpListener server)
        {
            try
            {
                while (true)
                {
                    var client = server.AcceptTcpClient();
                    lock (gate)
                    {
                        if (listener != server) { client.Close(); return; }
                        if (clients.Count >= 32) { client.Close(); continue; }
                        clients.Add(client);
                    }
                    ThreadPool.QueueUserWorkItem(delegate { Serve(client, server); });
                }
            }
            catch (Exception ex)
            {
                lock (gate)
                {
                    if (listener != server) return;
                    journal.Add(Config.Name, "异常", "监听中断 · " + ex.Message); Stop();
                }
            }
        }
        void Serve(TcpClient client, TcpListener server)
        {
            string remote = "";
            try
            {
                client.NoDelay = true; client.SendTimeout = 10000;
                remote = client.Client.RemoteEndPoint.ToString();
                string context="客户端 "+remote+" → 设备 "+client.Client.LocalEndPoint;
                journal.Add(Config.Name, "连接", remote + " 已连接");
                using (var stream = client.GetStream())
                {
                    Action<string> trace = delegate(string msg) { journal.Add(Config.Name, "通信", msg); };
                    Action<string> error=delegate(string msg) { journal.Add(Config.Name,"异常",msg+"\r\n"+context); };
                    if (Config.Protocol == "Modbus TCP") ModbusProtocol.Serve(stream, Config, Memory, trace,error);
                    else if (Config.Protocol == S7Memory.Protocol) S7Protocol.Serve(stream, Config, Memory.S7, trace,error);
                    else FinsProtocol.Serve(stream, Config, Memory, trace,error);
                }
            }
            catch (Exception ex)
            {
                lock (gate) if (listener == server) journal.Add(Config.Name, "异常", Config.Protocol+" · 客户端 "+remote+" · 监听 "+Config.BindIP+":"+Config.Port+"\r\n"+ex);
            }
            finally
            {
                lock (gate)
                {
                    if (clients.Remove(client)) journal.Add(Config.Name, "连接", remote + " 已断开");
                }
                client.Close();
            }
        }
        internal void Shutdown()
        {
            lock(gate) closed=true;
            Stop();
        }
        internal void Stop()
        {
            if(Config.Protocol==OpcDevice.Protocol)
            {
                OpcDevice stopping;
                lock(gate) { generation++; preparing=false; stopping=opc; opc=null; }
                if(stopping!=null)stopping.Dispose();
                return;
            }
            AliasLease lease;
            lock (gate)
            {
                generation++; preparing=false;
                if (listener == null) return;
                var server = listener; listener = null; server.Stop();
                foreach (var client in clients) client.Close();
                clients.Clear();
                lease=addressLease; addressLease=null;
                journal.Add(Config.Name, "设备", "已停止监听");
            }
            if(lease!=null)
            {
                try { lease.Dispose(); }
                catch(Exception ex) { journal.Add(Config.Name,"异常","临时 IP 释放失败 · "+ex.Message); }
            }
        }
    }
}
