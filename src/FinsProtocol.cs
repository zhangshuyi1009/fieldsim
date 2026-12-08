using System;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Runtime.CompilerServices;

namespace FieldSim
{
    // Omron W421 section 7-4 (transport) and W342 sections 5-2/5-3 (memory commands).
    internal static class FinsProtocol
    {
        private const int FrameLimit = 2012;
        private static readonly byte[] NoData = new byte[0];
        private static readonly ConditionalWeakTable<DeviceMemory, HashSet<int>> Clients =
            new ConditionalWeakTable<DeviceMemory, HashSet<int>>();

        public static void Serve(NetworkStream stream, DeviceConfig cfg, DeviceMemory mem, Action<string> log, Action<string> error = null)
        {
            error=error??log??delegate { };
            HashSet<int> clients = Clients.GetOrCreateValue(mem);
            int clientNode = 0;
            int serverNode = cfg.FinsNode;
            try
            {
                byte[] header = new byte[16];
                while (ReadAll(stream, header))
                {
                    if (ReadUInt32(header, 0) != 0x46494e53)
                    {
                        error("FINS/TCP 错误 0x01 · 报文未以 FINS 标识开头，请核对客户端驱动。头部："+BitConverter.ToString(header));
                        Send(stream, 3, 1, NoData);
                        return;
                    }
                    uint length = ReadUInt32(header, 4);
                    uint command = ReadUInt32(header, 8);
                    if (command == 3) {error("对端发送 FINS/TCP 错误通知，错误码 0x"+ReadUInt32(header,12).ToString("X8")+"。头部："+BitConverter.ToString(header));return;}
                    if (length < 8 || length > FrameLimit + 8)
                    {
                        error("FINS/TCP 错误 0x02 · 长度 "+length+" 超出 8～"+(FrameLimit+8)+"。头部："+BitConverter.ToString(header));
                        Send(stream, 3, 2, NoData);
                        return;
                    }
                    if (ReadUInt32(header, 12) != 0 || command != (clientNode == 0 ? 0u : 2u))
                    {
                        error("FINS/TCP 错误 0x03 · 收到命令 "+command+"，当前期望 "+(clientNode==0?"节点握手 0":"数据命令 2")+"，请求错误字段应为 0。头部："+BitConverter.ToString(header));
                        Send(stream, 3, 3, NoData);
                        return;
                    }
                    byte[] frame = new byte[(int)length - 8];
                    if (!ReadAll(stream, frame)) { error("FINS/TCP 对端在帧接收完成前断开。头部："+BitConverter.ToString(header));return; }
                    if (command == 0)
                    {
                        int handshakeCode = frame.Length == 4
                            ? ReserveNode(clients, ReadUInt32(frame, 0), serverNode, out clientNode)
                            : 2;
                        byte[] nodes = new byte[8];
                        WriteUInt32(nodes, 0, (uint)clientNode);
                        WriteUInt32(nodes, 4, (uint)serverNode);
                        Send(stream, 1, handshakeCode, nodes);
                        if (handshakeCode != 0)
                        {
                            string why= handshakeCode==2?"节点字段应为 4 字节":handshakeCode==0x23?"源节点超出 0～254":
                                handshakeCode==0x24?"源节点与服务端相同":handshakeCode==0x21?"源节点已被其他连接占用":"自动分配的节点已用完";
                            error("FINS/TCP 握手错误 0x"+handshakeCode.ToString("X2")+" · "+why+"；服务端节点 "+serverNode+"，请求数据："+BitConverter.ToString(frame));
                            return;
                        }
                        continue;
                    }
                    if (frame.Length < 12)
                    {
                        error("FINS/TCP 错误 0x02 · FINS 命令帧只有 "+frame.Length+" 字节，至少需要 12 字节。请求："+BitConverter.ToString(frame));
                        Send(stream, 3, 2, NoData);
                        return;
                    }
                    if ((frame[0] & 0x40) != 0) continue; // Response frames require no reply.
                    byte[] data = NoData;
                    int endCode;
                    if (frame[4] != serverNode && frame[4] != 0)
                        endCode = 0x0201;
                    else if (frame[5] != 0)
                        endCode = 0x0202;
                    else
                        endCode = Execute(frame, mem, out data);
                    if ((frame[0] & 1) == 0)
                    {
                        byte[] reply = new byte[14 + data.Length];
                        reply[0] = (byte)(frame[0] | 0x40);
                        reply[2] = frame[2];
                        Array.Copy(frame, 6, reply, 3, 3);
                        Array.Copy(frame, 3, reply, 6, 3);
                        Array.Copy(frame, 9, reply, 9, 3); // SID and command code.
                        WriteWord(reply, 12, endCode);
                        Array.Copy(data, 0, reply, 14, data.Length);
                        Send(stream, 2, 0, reply);
                    }
                    if(endCode!=0)
                        error(Describe(frame,endCode)+" · SID "+frame[9]+" · 源节点 "+frame[7]+" → 目标节点 "+frame[4]+"，单元 "+frame[5]+" · "+
                            Explain(frame,endCode,serverNode,mem)+((frame[0]&1)!=0?"（请求标记为无需应答）":"")+"\r\n请求 FINS 帧："+BitConverter.ToString(frame));
                    else if (log != null) log(Describe(frame,0));
                }
            }
            finally
            {
                if (clientNode != 0)
                    lock (clients) clients.Remove(clientNode);
            }
        }

        private static string Describe(byte[] frame, int endCode)
        {
            string action = string.Format("FINS {0:X2}{1:X2}", frame[10], frame[11]);
            if (frame.Length >= 18 && frame[10] == 1 && (frame[11] == 1 || frame[11] == 2))
            {
                string area = AreaName(frame[12]) ?? frame[12].ToString("X2");
                if (area == "HRF") area = "HR";
                bool bits = frame[12] < 0x80;
                action = string.Format("FINS {0} {1} {2}{3} × {4}",
                    frame[11] == 1 ? "读取" : "写入", area, ReadWord(frame, 13),
                    bits ? "." + frame[15] : "", ReadWord(frame, 16));
            }
            return endCode == 0 ? action : action + " · 命令 "+frame[10].ToString("X2")+frame[11].ToString("X2")+" · 结束码 0x" + endCode.ToString("X4");
        }

        static string Explain(byte[] p,int code,int serverNode,DeviceMemory mem)
        {
            switch(code)
            {
                case 0x0201:return "目标节点不匹配，设备节点为 "+serverNode+"。";
                case 0x0202:return "目标单元不匹配，请选择 CPU 单元 0。";
                case 0x0401:return "不支持此命令，请使用存储区读 0101 或写 0102。";
                case 0x1001:return "读取命令长度应为 18 字节，实际 "+p.Length+"。";
                case 0x1002:return "命令缺少地址或数量字段，实际 "+p.Length+" 字节，至少需要 18。";
                case 0x1003:return "写入数据长度与声明数量不符，实际数据 "+(p.Length-18)+" 字节。";
                case 0x1004:return "位数据值超出范围，仅接受 00 或 01。";
                case 0x1101:return "未知存储区代码 0x"+p[12].ToString("X2")+"，请选 DM、CIO、WR、HR 或 AR。";
                case 0x110b:return "请求的应答超过帧长度限制，请减少单次读取数量。";
                default:
                    bool bits=p[12]<0x80;
                    if(p[15]>(bits?15:0)) return bits?"位号必须在 0～15 之间。":"按字访问时位号必须为 0。";
                    int n=ReadWord(p,16);
                    return mem.DescribeGap(AreaName(p[12]),ReadWord(p,13),bits?(p[15]+n+15)/16:n);
            }
        }

        private static int ReserveNode(HashSet<int> clients, uint requested, int server, out int node)
        {
            node = 0;
            if (requested > 254) return 0x23;
            if (requested == server) return 0x24;
            lock (clients)
            {
                if (requested != 0)
                {
                    if (!clients.Add((int)requested)) return 0x21;
                    node = (int)requested;
                    return 0;
                }
                for (int candidate = 239; candidate <= 254; candidate++)
                {
                    if (candidate != server && clients.Add(candidate))
                    {
                        node = candidate;
                        return 0;
                    }
                }
                return 0x25;
            }
        }

        private static string AreaName(byte code)
        {
            switch (code)
            {
                case 0x02: case 0x82: return "DM";
                case 0x30: case 0xb0: return "CIO";
                case 0x31: case 0xb1: return "WR";
                case 0x32: case 0xb2: return "HRF";
                case 0x33: case 0xb3: return "AR";
                default: return null;
            }
        }

        private static int Execute(byte[] frame, DeviceMemory mem, out byte[] output)
        {
            output = NoData;
            bool read = frame[11] == 1;
            if (frame[10] != 1 || (!read && frame[11] != 2)) return 0x0401;
            if (frame.Length < 18) return 0x1002;
            string area = AreaName(frame[12]);
            if (area == null) return 0x1101;
            int start = ReadWord(frame, 13);
            int bit = frame[15];
            bool bits = frame[12] < 0x80;
            if ((bits && bit > 15) || (!bits && bit != 0)) return 0x1103;
            int count = ReadWord(frame, 16);
            int dataLength = bits ? count : count * 2;
            if (read && frame.Length != 18) return 0x1001;
            if (!read && frame.Length != 18 + dataLength) return 0x1003;
            if (count == 0) return 0;
            int words = bits ? (bit + count + 15) / 16 : count;
            if (start + words > 65536) return 0x1104;
            if (read)
            {
                if (14 + dataLength > FrameLimit) return 0x110b;
                ushort[] values;
                if (!mem.TryRead(area, start, words, out values)) return RangeError(mem, area, start);
                output = new byte[dataLength];
                if (bits)
                {
                    for (int i = 0; i < count; i++)
                        output[i] = (byte)((values[(bit + i) / 16] >> ((bit + i) % 16)) & 1);
                }
                else
                {
                    for (int i = 0; i < count; i++) WriteWord(output, 2 * i, values[i]);
                }
                return 0;
            }
            if (bits)
            {
                bool[] values = new bool[count];
                for (int i = 0; i < count; i++)
                {
                    if (frame[18 + i] > 1) return 0x1004;
                    values[i] = frame[18 + i] == 1;
                }
                return mem.TryWriteBits(area, start, bit, values) ? 0 : RangeError(mem, area, start);
            }
            ushort[] writeValues = new ushort[count];
            for (int i = 0; i < count; i++) writeValues[i] = (ushort)ReadWord(frame, 18 + i * 2);
            return mem.TryWrite(area, start, writeValues) ? 0 : RangeError(mem, area, start);
        }

        private static int RangeError(DeviceMemory mem, string area, int start)
        {
            ushort[] ignored;
            return mem.TryRead(area, start, 1, out ignored) ? 0x1104 : 0x1103;
        }

        private static bool ReadAll(NetworkStream stream, byte[] buffer)
        {
            int pos = 0;
            while (pos < buffer.Length)
            {
                int read = stream.Read(buffer, pos, buffer.Length - pos);
                if (read == 0) return false;
                pos += read;
            }
            return true;
        }

        private static void Send(NetworkStream stream, int command, int error, byte[] payload)
        {
            byte[] packet = new byte[16 + payload.Length];
            WriteUInt32(packet, 0, 0x46494e53);
            WriteUInt32(packet, 4, (uint)(payload.Length + 8));
            WriteUInt32(packet, 8, (uint)command);
            WriteUInt32(packet, 12, (uint)error);
            Array.Copy(payload, 0, packet, 16, payload.Length);
            stream.Write(packet, 0, packet.Length);
        }

        private static int ReadWord(byte[] data, int pos)
        {
            return data[pos] << 8 | data[pos + 1];
        }

        private static uint ReadUInt32(byte[] data, int pos)
        {
            return ((uint)ReadWord(data, pos) << 16) | (uint)ReadWord(data, pos + 2);
        }

        private static void WriteWord(byte[] data, int pos, int value)
        {
            data[pos] = (byte)(value >> 8);
            data[pos + 1] = (byte)value;
        }

        private static void WriteUInt32(byte[] data, int pos, uint value)
        {
            WriteWord(data, pos, (int)(value >> 16));
            WriteWord(data, pos + 2, (int)(value & 65535));
        }
    }
}
