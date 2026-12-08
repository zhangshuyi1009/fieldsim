using System;
using System.Net.Sockets;

namespace FieldSim
{
    internal static class ModbusProtocol
    {
        static readonly string[] ReadAreas = { "", "COIL", "DI", "HR", "IR" };

        public static void Serve(NetworkStream stream, DeviceConfig cfg, DeviceMemory mem, Action<string> log, Action<string> error = null)
        {
            error=error??log;
            var header = new byte[7];
            while (ReadFully(stream, header))
            {
                int length = GetWord(header, 4);
                if (GetWord(header, 2) != 0 || length < 2 || length > 254)
                {
                    error("Modbus TCP 报文头无效，连接已关闭。协议 ID="+GetWord(header,2)+"（应为 0），长度="+length+"（应为 2～254）。收到 MBAP："+BitConverter.ToString(header));
                    return;
                }
                var request = new byte[length - 1];
                if (!ReadFully(stream, request)) { error("Modbus TCP 请求未收全，MBAP："+BitConverter.ToString(header)+"，期望 PDU 字节数 "+request.Length+"。");return; }
                string context="Modbus TCP · 事务 "+GetWord(header,0)+" · Unit ID "+header[6]+" · "+Describe(request);
                if (header[6] != cfg.UnitId)
                {
                    error(context+" · 忽略请求，无应答。设备站号为 "+cfg.UnitId+"，请将 FieldSim 站号与 WinCC 远程从站地址设为同一值。\r\n请求 PDU："+BitConverter.ToString(request));
                    continue;
                }

                byte[] response = Process(request, mem);
                var frame = new byte[header.Length + response.Length];
                Buffer.BlockCopy(header, 0, frame, 0, header.Length);
                PutWord(frame, 4, response.Length + 1);
                Buffer.BlockCopy(response, 0, frame, header.Length, response.Length);
                stream.Write(frame, 0, frame.Length);

                if(response[0]>=0x80)
                {
                    int code=response[1];
                    string reason=code==1?"不支持此功能码。支持 FC01、02、03、04、05、06、15、16（十进制）。":
                        code==2?mem.DescribeGap(Area(request[0]),GetWord(request,1),Quantity(request)):InvalidValue(request);
                    error(context+" · 异常码 0x"+code.ToString("X2")+" · "+reason+"\r\n请求 PDU："+BitConverter.ToString(request)+"\r\n应答 PDU："+BitConverter.ToString(response));
                }
                else log(context+" · 完成");
            }
        }

        static string Area(int fc)
        {
            if(fc>=1 && fc<=4) return ReadAreas[fc];
            if(fc==5 || fc==15) return "COIL";
            return fc==6 || fc==16?"HR":null;
        }
        static int Quantity(byte[] p)
        {
            return p[0]==5 || p[0]==6?1:GetWord(p,3);
        }
        static string Describe(byte[] p)
        {
            int fc=p[0]; string text="FC"+fc.ToString("D2");
            string area=Area(fc);
            if(area==null || p.Length<3) return text;
            int start=GetWord(p,1);
            text+=(fc<=4?" 读取 ":" 写入 ")+area+" "+start;
            if(p.Length>=5)
            {
                int count=Quantity(p);
                if(count>1) text+="～"+(start+count-1);
                text+="（数量 "+count+"）";
            }
            return text;
        }
        static string InvalidValue(byte[] p)
        {
            int fc=p[0]; bool multi=fc==15 || fc==16;
            if((!multi && p.Length!=5) || (multi && p.Length<6))
                return "请求 PDU 长度为 "+p.Length+" 字节，"+(multi?"缺少写入头部或数据。":"此功能要求 5 字节。");
            if(fc==5) return "单线圈写入值 0x"+GetWord(p,3).ToString("X4")+" 无效，应为 FF00 或 0000。";
            int n=Quantity(p),max=fc<=2?2000:fc==15?1968:fc==16?123:125;
            if(n<1 || n>max) return "请求数量 "+n+" 超出范围 1～"+max+"。";
            return "写入数据长度不一致。声明 "+p[5]+" 字节，实际 "+(p.Length-6)+" 字节，按数量应为 "+(fc==15?(n+7)/8:n*2)+" 字节。";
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
