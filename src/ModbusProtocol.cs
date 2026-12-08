using System;
using System.Net.Sockets;

namespace FieldSim
{
    internal static class ModbusProtocol
    {
        static readonly string[] ReadAreas = { "", "COIL", "DI", "HR", "IR" };

        public static void Serve(NetworkStream stream, DeviceConfig cfg, DeviceMemory mem, Action<string> log)
        {
            var header = new byte[7];
            while (ReadFully(stream, header))
            {
                int length = GetWord(header, 4);
                if (GetWord(header, 2) != 0 || length < 2 || length > 254)
                {
                    log("Modbus TCP 报文头无效，连接已关闭");
                    return;
                }
                var request = new byte[length - 1];
                if (!ReadFully(stream, request)) return;
                if (header[6] != cfg.UnitId)
                {
                    log(String.Format("忽略站号 {0} 的请求，本机站号 {1}", header[6], cfg.UnitId));
                    continue;
                }

                byte[] response = Process(request, mem);
                var frame = new byte[header.Length + response.Length];
                Buffer.BlockCopy(header, 0, frame, 0, header.Length);
                PutWord(frame, 4, response.Length + 1);
                Buffer.BlockCopy(response, 0, frame, header.Length, response.Length);
                stream.Write(frame, 0, frame.Length);

                string address = request.Length >= 3 ? "  地址 " + GetWord(request, 1) : "";
                string result = response[0] >= 0x80 ? "异常码 " + response[1].ToString("X2") : "完成";
                log(String.Format("Modbus FC{0:D2}{1}  {2}", request[0], address, result));
            }
        }

        static byte[] Process(byte[] request, DeviceMemory mem)
        {
            byte function = request[0];
            switch (function)
            {
                case 1: case 2: case 3: case 4:
                    return ReadRange(request, mem);
                case 5: case 6:
                    return WriteSingle(request, mem);
                case 15: case 16:
                    return WriteMultiple(request, mem);
                default:
                    return ExceptionResponse(function, 1);
            }
        }

        static byte[] ReadRange(byte[] request, DeviceMemory mem)
        {
            byte function = request[0];
            if (request.Length != 5) return ExceptionResponse(function, 3);
            bool bits = function <= 2;
            int count = GetWord(request, 3);
            if (count < 1 || count > (bits ? 2000 : 125)) return ExceptionResponse(function, 3);
            ushort[] values;
            if (!mem.TryRead(ReadAreas[function], GetWord(request, 1), count, out values))
                return ExceptionResponse(function, 2);
            int byteCount = bits ? (count + 7) / 8 : count * 2;
            var response = new byte[2 + byteCount];
            response[0] = function;
            response[1] = (byte)byteCount;
            for (int i = 0; i < count; i++)
            {
                if (bits) response[2 + i / 8] |= (byte)((values[i] & 1) << (i % 8));
                else PutWord(response, 2 + i * 2, values[i]);
            }
            return response;
        }

        static byte[] WriteSingle(byte[] request, DeviceMemory mem)
        {
            byte function = request[0];
            if (request.Length != 5) return ExceptionResponse(function, 3);
            bool coil = function == 5;
            int raw = GetWord(request, 3);
            if (coil && raw != 0 && raw != 0xff00) return ExceptionResponse(function, 3);
            ushort value = (ushort)(coil && raw != 0 ? 1 : raw);
            if (!mem.TryWrite(coil ? "COIL" : "HR", GetWord(request, 1), new[] { value }))
                return ExceptionResponse(function, 2);
            return request;
        }

        static byte[] WriteMultiple(byte[] request, DeviceMemory mem)
        {
            byte function = request[0];
            if (request.Length < 6) return ExceptionResponse(function, 3);
            bool bits = function == 15;
            int count = GetWord(request, 3);
            if (count < 1 || count > (bits ? 1968 : 123)) return ExceptionResponse(function, 3);
            int byteCount = bits ? (count + 7) / 8 : count * 2;
            if (request[5] != byteCount || request.Length != 6 + byteCount)
                return ExceptionResponse(function, 3);
            var values = new ushort[count];
            for (int i = 0; i < count; i++)
                values[i] = bits ? (ushort)((request[6 + i / 8] >> (i % 8)) & 1)
                                 : (ushort)GetWord(request, 6 + i * 2);
            if (!mem.TryWrite(bits ? "COIL" : "HR", GetWord(request, 1), values))
                return ExceptionResponse(function, 2);
            var response = new byte[5];
            Buffer.BlockCopy(request, 0, response, 0, response.Length);
            return response;
        }

        static byte[] ExceptionResponse(byte function, byte code)
        {
            return new[] { (byte)(0x80 | function), code };
        }

        static int GetWord(byte[] bytes, int offset)
        {
            return (bytes[offset] << 8) | bytes[offset + 1];
        }

        static void PutWord(byte[] bytes, int offset, int value)
        {
            bytes[offset] = (byte)(value >> 8);
            bytes[offset + 1] = (byte)value;
        }

        static bool ReadFully(NetworkStream stream, byte[] bytes)
        {
            int offset = 0;
            while (offset < bytes.Length)
            {
                int received = stream.Read(bytes, offset, bytes.Length - offset);
                if (received == 0) return false;
                offset += received;
            }
            return true;
        }
    }
}
