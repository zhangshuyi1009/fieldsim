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

        public static void Serve(NetworkStream stream, DeviceConfig cfg, DeviceMemory mem, Action<string> log)
        {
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
                        Send(stream, 3, 1, NoData);
                        return;
                    }
                    uint length = ReadUInt32(header, 4);
                    uint command = ReadUInt32(header, 8);
                    if (command == 3) return; // Peer is closing after a transport error.
                    if (length < 8 || length > FrameLimit + 8)
                    {
                        Send(stream, 3, 2, NoData);
                        return;
                    }
                    if (ReadUInt32(header, 12) != 0 || command != (clientNode == 0 ? 0u : 2u))
                    {
                        Send(stream, 3, 3, NoData);
                        return;
                    }
                    byte[] frame = new byte[(int)length - 8];
                    if (!ReadAll(stream, frame)) return;
                    if (command == 0)
                    {
                        int error = frame.Length == 4
                            ? ReserveNode(clients, ReadUInt32(frame, 0), serverNode, out clientNode)
                            : 2;
                        byte[] nodes = new byte[8];
                        WriteUInt32(nodes, 0, (uint)clientNode);
                        WriteUInt32(nodes, 4, (uint)serverNode);
                        Send(stream, 1, error, nodes);
                        if (error != 0) return;
                        continue;
                    }
                    if (frame.Length < 12)
                    {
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
                    if (log != null) log(Describe(frame, endCode));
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
            return endCode == 0 ? action : action + "  错误 " + endCode.ToString("X4");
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
