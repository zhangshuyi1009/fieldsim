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
    }
    internal sealed class EventLog
    {
        readonly Queue<LogEntry> entries = new Queue<LogEntry>();
        long sequence;
        internal long Version { get { lock (entries) return sequence; } }
        internal void Add(string device, string kind, string message)
        {
            lock (entries)
            {
                entries.Enqueue(new LogEntry { Time = DateTime.Now, Device = device, Kind = kind, Message = message, Sequence = ++sequence });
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
        internal readonly DeviceConfig Config;
        internal readonly DeviceMemory Memory;
        internal bool Running { get { lock (gate) return listener != null; } }
        internal int Connections { get { lock (gate) return clients.Count; } }
        internal DeviceHost(DeviceConfig cfg, EventLog journal)
        {
            Config = cfg; Memory = new DeviceMemory(cfg); this.journal = journal;
        }
        internal void Start()
        {
            lock (gate)
            {
                if (listener != null) return;
                var server = new TcpListener(IPAddress.Parse(Config.BindIP), Config.Port);
                try
                {
                    server.ExclusiveAddressUse = true;
                    server.Start(32); listener = server;
                    new Thread(new ThreadStart(delegate { Accept(server); })) { IsBackground = true }.Start();
                    journal.Add(Config.Name, "设备", "开始监听 " + Config.BindIP + ":" + Config.Port);
                }
                catch { server.Stop(); listener = null; throw; }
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
                journal.Add(Config.Name, "连接", remote + " 已连接");
                using (var stream = client.GetStream())
                {
                    Action<string> trace = delegate(string msg) { journal.Add(Config.Name, "通信", msg); };
                    if (Config.Protocol == "Modbus TCP") ModbusProtocol.Serve(stream, Config, Memory, trace);
                    else FinsProtocol.Serve(stream, Config, Memory, trace);
                }
            }
            catch (Exception ex)
            {
                lock (gate) if (listener == server) journal.Add(Config.Name, "异常", remote + " · " + ex.Message);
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
        internal void Stop()
        {
            lock (gate)
            {
                if (listener == null) return;
                var server = listener; listener = null; server.Stop();
                foreach (var client in clients) client.Close();
                clients.Clear();
                journal.Add(Config.Name, "设备", "已停止监听");
            }
        }
    }
}
