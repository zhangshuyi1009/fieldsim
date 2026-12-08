using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace FieldSim
{
    internal sealed class S7Memory
    {
        readonly Dictionary<string,Dictionary<int,byte>> banks=new Dictionary<string,Dictionary<int,byte>>();
        readonly Dictionary<string,int> lengths = new Dictionary<string,int>();
        internal const string Protocol="Siemens S7";
        internal static bool IsDB(string area) {return area!=null && area.StartsWith("DB",StringComparison.Ordinal);}
        internal static string Address(PointConfig p)
        {
            string prefix=IsDB(p.Area)?p.Area+".DB":p.Area;
            return prefix+(p.IsAlarm?(IsDB(p.Area)?"X":""):"W")+p.Address+(p.IsAlarm?"."+p.Bit:"");
        }
        internal static bool Parse(string bank,string address,bool bit, out PointConfig p)
        {
            p=new PointConfig {Area=bank,IsAlarm=bit};
            string pattern=bank=="DB"?(bit?@"^DB([1-9][0-9]{0,4})\.DBX([0-9]{1,5})\.([0-7])$":@"^DB([1-9][0-9]{0,4})\.DBW([0-9]{1,5})$"):
                (bit?@"^(?:"+Regex.Escape(bank)+@")?([0-9]{1,5})\.([0-7])$":@"^(?:"+Regex.Escape(bank)+@"W)?([0-9]{1,5})$");
            var match=Regex.Match(address.Trim().ToUpperInvariant(),pattern);
            if(!match.Success)return false;
            int ix=1;
            if(bank=="DB"){int db=int.Parse(match.Groups[ix++].Value);if(db>65535)return false;p.Area="DB"+db;}
            p.Address=int.Parse(match.Groups[ix++].Value);p.Bit=bit?int.Parse(match.Groups[ix].Value):0;
            return p.Address<=(bit?65535:65534);
        }
        internal S7Memory(IEnumerable<PointConfig> points)
        {
            var masks=new Dictionary<string,Dictionary<int,byte>>();
            var names=new HashSet<string>();
            foreach(var p in points)
            {
                PointConfig parsed;
                if(p==null || string.IsNullOrWhiteSpace(p.Name) || p.Area==null ||
                    !(IsDB(p.Area)||p.Area=="I"||p.Area=="Q"||p.Area=="M") ||
                    !Parse(IsDB(p.Area)?"DB":p.Area,Address(p),p.IsAlarm,out parsed) || parsed.Area!=p.Area ||
                    p.Bit!=parsed.Bit || p.Value<0 || p.Value>(p.IsAlarm?1:65535))
                    throw new InvalidDataException("S7 点位无效。字地址示例 DB1.DBW0，位地址示例 DB1.DBX2.0。");
                if(!names.Add(Address(p)))throw new InvalidDataException("S7 地址重复："+Address(p));
                if(!banks.ContainsKey(p.Area)){banks.Add(p.Area,new Dictionary<int,byte>());masks.Add(p.Area,new Dictionary<int,byte>());}
                for(int i=0;i<(p.IsAlarm?1:2);i++)
                {
                    int addr=p.Address+i;byte existing,mask;
                    int end; lengths.TryGetValue(p.Area,out end);
                    lengths[p.Area]=Math.Max(end,(addr+2)&~1);
                    banks[p.Area].TryGetValue(addr,out existing);masks[p.Area].TryGetValue(addr,out mask);
                    int bits=p.IsAlarm?1<<p.Bit:255;
                    byte value=(byte)(p.IsAlarm?p.Value<<p.Bit:p.Value>>(i==0?8:0));
                    if(((existing^value)&bits&mask)!=0)throw new InvalidDataException("S7 重叠地址的初值冲突："+Address(p));
                    banks[p.Area][addr]=(byte)((existing&~bits)|(value&bits));masks[p.Area][addr]=(byte)(mask|bits);
                }
            }
        }
        internal bool Transfer(string area,int offset,int bit,byte[] bytes,bool write)
        {
            lock(banks){
                Dictionary<int,byte> bank;
                if(!banks.TryGetValue(area,out bank)||bytes.Length==0||offset<0||offset+bytes.Length>lengths[area])return false;
                for(int i=0;i<bytes.Length;i++){
                    byte prev;bank.TryGetValue(offset+i,out prev);
                    if(write) bank[offset+i]=bit<0?bytes[i]:(byte)((prev&~(1<<bit))|((bytes[i]&1)<<bit));
                    else bytes[i]=bit<0?prev:(byte)((prev>>bit)&1);
                }
                return true;
            }
        }
    }

    internal static class S7Protocol
    {
        static int Word(byte[] b,int i){return (b[i]<<8)|b[i+1];}
        static int PayloadSize(int transport,int length) { return transport==3||transport==4||transport==5?(length+7)/8:length; }
        static byte[] Read(NetworkStream s,int size)
        {
            var b=new byte[size];
            for(int i=0;i<size;){int n=s.Read(b,i,size-i);if(n==0){if(i==0)return null;throw new EndOfStreamException("S7 帧被截断。");}i+=n;}
            return b;
        }
        static void Send(NetworkStream s,byte[] payload)
        {
            int len=payload.Length+4;
            var frame=new byte[len];frame[0]=3;frame[2]=(byte)(len>>8);frame[3]=(byte)len;
            Buffer.BlockCopy(payload,0,frame,4,payload.Length);s.Write(frame,0,frame.Length);
        }
        internal static void Serve(NetworkStream s,DeviceConfig cfg,S7Memory mem,Action<string> log,Action<string> error)
        {
            int stage=0,limit=480;
            while(true){
                byte[] header=Read(s,4);if(header==null)return;
                int len=Word(header,2);
                if(header[0]!=3||header[1]!=0||len<7||len>4096)throw new InvalidDataException("S7 TPKT 头部无效。");
                var p=Read(s,len-4);if(p==null)throw new EndOfStreamException("S7 TPKT 负载缺失。");
                if(stage==0){
                    if(p.Length<7||p[0]+1!=p.Length||p[1]!=0xe0)throw new InvalidDataException("需要 ISO-on-TCP COTP CR。");
                    byte[] src=null,dst=null;byte tpdu=10;
                    for(int i=7;i<p.Length;){
                        if(i+2>p.Length||i+2+p[i+1]>p.Length)throw new InvalidDataException("COTP 参数长度无效。");
                        int size=p[i+1];byte code=p[i];
                        if((code==0xc1||code==0xc2)&&size==2){var tsap=new[]{p[i+2],p[i+3]};if(code==0xc1)src=tsap;else dst=tsap;}
                        if(code==0xc0 && size==1)tpdu=(byte)Math.Min(10,(int)p[i+2]);i+=2+size;
                    }
                    if(src==null||dst==null||dst[1]!=cfg.S7Slot||tpdu<7)
                        throw new InvalidDataException("S7 COTP 连接参数不匹配。设备机架 0、槽 "+cfg.S7Slot+
                            "；收到的目标 TSAP "+(dst==null?"缺失":BitConverter.ToString(dst)+"（机架 "+(dst[1]>>5)+"、槽 "+(dst[1]&31)+"）")+
                            "。请求 COTP："+BitConverter.ToString(p));
                    Send(s,new byte[]{17,0xd0,p[4],p[5],0,1,0,0xc1,2,src[0],src[1],0xc2,2,dst[0],dst[1],0xc0,1,tpdu});
                    limit=Math.Min(960,(1<<tpdu)-3);stage=1;continue;
                }
                if(p.Length>=2 && p[1]==0x80)return;
                if(p.Length<14 || p[0]!=2 || p[1]!=0xf0 || p[2]!=0x80 || p[3]!=0x32 || p[4]!=1 ||
                    13+Word(p,9)+Word(p,11)!=p.Length || Word(p,9)<1)throw new InvalidDataException("S7 Job 长度或消息类型无效。");
                byte op=p[13]; byte[] param; var data=new List<byte>();
                if(stage==1 && op==0xf0 && Word(p,9)==8 && Word(p,11)==0){
                    limit=Math.Min(limit,Word(p,19));if(limit<64)throw new InvalidDataException("S7 PDU 协商长度过小。");
                    param=new byte[]{0xf0,0,0,1,0,1,(byte)(limit>>8),(byte)limit};stage=2;log("S7 通信协商完成，PDU "+limit);
                }else if(stage==2 && (op==4||op==5)){
                    if(p.Length<15 || p.Length-3>limit)throw new InvalidDataException("S7 作业超出协商 PDU。");
                    int n=p[14],pos=15+12*n;
                    if(n<1||Word(p,9)!=2+n*12 || pos>p.Length || (op==4 && pos!=p.Length))throw new InvalidDataException("S7 变量列表长度无效。");
                    param=new[]{op,(byte)n};
                    if(14+4*n>limit && op==4)throw new InvalidDataException("S7 返回项目数超出协商 PDU。");
                    if(op==5){
                        int end=pos;
                        for(int j=0;j<n;j++){
                            if(end+4>p.Length)throw new InvalidDataException("S7 写数据缺少头部。");
                            int bytes=PayloadSize(p[end+1],Word(p,end+2));
                            end+=4+bytes+(j+1<n?bytes%2:0);
                        }
                        if(end!=p.Length)throw new InvalidDataException("S7 写入长度不匹配。");
                    }
                    for(int j=0;j<n;j++){
                        int k=15+12*j, type=p[k+3],count=Word(p,k+4),db=Word(p,k+6),code=p[k+8];
                        int address=(p[k+9]<<16)|Word(p,k+10),offset=address>>3,bit=type==1?address%8:-1;
                        string area=code==0x84?"DB"+db:code==0x81?"I":code==0x82?"Q":code==0x83?"M":null;
                        int width=type==1||type==2||type==3?1:type==4||type==5?2:type>=6&&type<=8?4:0;
                        int size=width*count;
                        byte rc=0xff;
                        if(p[k]!=0x12||p[k+1]!=10||p[k+2]!=0x10||width==0||(type==1&&count!=1))rc=6;
                        else if(area==null || (code!=0x84 && db!=0) || count==0 || (bit<0&&address%8!=0))rc=5;
                        int transport=type==1?3:type==7?6:type==8?7:type==5?5:4;
                        int lengthField=(transport==3||transport==6||transport==7)?size:size*8;
                        byte[] bytes=null;
                        if(op==5){
                            if(pos+4>p.Length)throw new InvalidDataException("S7 写数据缺少头部。");
                            int wire=p[pos+1],declared=Word(p,pos+2);
                            int actual=PayloadSize(wire,declared);
                            if(pos+4+actual>p.Length)throw new InvalidDataException("S7 写数据被截断。");
                            if(actual!=size || wire!=transport || declared!=lengthField)rc=7;
                            if(rc==255){bytes=new byte[size];Buffer.BlockCopy(p,pos+4,bytes,0,size);if(bit>=0&&bytes[0]>1)rc=7;}
                            pos+=4+actual+(j+1<n?(actual%2):0);
                        }else if(rc==255){
                            if(14+data.Count+4+size+(j+1<n?size%2:0)+4*(n-j-1)>limit)rc=5;
                            else bytes=new byte[size];
                        }
                        if(rc==255 && !mem.Transfer(area,offset,bit,bytes,op==5))rc=5;
                        string desc="S7 "+(op==4?"读取 ":"写入 ")+(area??("区域 "+code))+" 字节 "+offset+(bit>=0?"."+bit:"")+"，元素数 "+count;
                        if(rc!=255)error(desc+"，返回码 0x"+rc.ToString("X2")+"。"+
                            (rc==5?"区域或字节范围无效。":rc==6?"不支持的变量规格或数据类型。":"写入数据类型或长度不匹配。")+
                            "\r\n请求项 "+(j+1)+"/"+n+" · 类型 0x"+type.ToString("X2")+" · 请求 COTP/S7："+BitConverter.ToString(p));
                        else log(desc);
                        data.Add(rc);
                        if(op==4){data.Add(rc==255?(byte)transport:(byte)0);data.Add(rc==255?(byte)(lengthField>>8):(byte)0);data.Add(rc==255?(byte)lengthField:(byte)0);
                            if(rc==255){data.AddRange(bytes);if(j+1<n && size%2==1)data.Add(0);}}
                    }
                    if(op==5 && pos!=p.Length)throw new InvalidDataException("S7 写入长度不匹配。");
                }else throw new InvalidDataException("此仿真设备支持 S7 Setup Communication、Read Var 和 Write Var。");
                var reply=new List<byte>{2,0xf0,0x80,0x32,3,0,0,p[7],p[8],0,(byte)param.Length,(byte)(data.Count>>8),(byte)data.Count,0,0};
                reply.AddRange(param);reply.AddRange(data);Send(s,reply.ToArray());
            }
        }
    }
}
