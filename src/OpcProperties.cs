using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Threading;

namespace FieldSim
{
    public sealed partial class DaServer
    {
        static readonly string[] propertyDescriptions={"Canonical Data Type","Value","Quality","Timestamp","Access Rights","Scan Rate"};
        const int UnknownProperty=unchecked((int)0xC0040203);
        readonly Dictionary<int,DaShutdown> shutdown=new Dictionary<int,DaShutdown>();
        int nextAdvice;
        public int QueryAvailableProperties(string item,out int count,out IntPtr ids,out IntPtr descriptions,out IntPtr types)
        {
            count=0;ids=descriptions=types=IntPtr.Zero;PointConfig point;
            if(!Device.Online)return DaNative.Offline;
            if(item==null||!Device.Items.TryGetValue(item,out point))return DaNative.Unknown;
            short[] vt={2,(short)(point.IsAlarm?11:18),2,7,3,4};
            count=vt.Length;ids=DaNative.Alloc(count,4);descriptions=DaNative.Alloc(count,IntPtr.Size);types=DaNative.Alloc(count,2);
            for(int k=0;k<count;k++){
                Marshal.WriteInt32(ids,k*4,k+1);Marshal.WriteInt16(types,k*2,vt[k]);
                Marshal.WriteIntPtr(descriptions,k*IntPtr.Size,Marshal.StringToCoTaskMemUni(propertyDescriptions[k]));
            }
            return 0;
        }
        public int GetItemProperties(string item,int count,IntPtr ids,out IntPtr values,out IntPtr errors)
        {
            values=errors=IntPtr.Zero;PointConfig p;
            if(!Device.Online)return DaNative.Offline;
            if(item==null||!Device.Items.TryGetValue(item,out p))return DaNative.Unknown;
            if(count<1||ids==IntPtr.Zero)return DaNative.Invalid;
            ushort current;if(!Device.Memory.TryReadPoint(p,out current))return DaNative.BadHandle;
            values=DaNative.Alloc(count,DaNative.VariantSize);errors=DaNative.Alloc(count,4);int hr=0;
            for(int k=0;k<count;k++){
                object value;
                switch(Marshal.ReadInt32(ids,k*4)){
                    case 1:value=(short)(p.IsAlarm?11:18);break;
                    case 2:value=p.IsAlarm?(object)(current!=0):current;break;
                    case 3:value=(short)0xc0;break;
                    case 4:value=DateTime.UtcNow;break;
                    case 5:value=3;break;
                    case 6:value=100f;break;
                    default:Marshal.WriteInt32(errors,k*4,UnknownProperty);hr=1;continue;
                }
                Marshal.GetNativeVariantForObject(value,values+k*DaNative.VariantSize);
            }
            return hr;
        }
        public int LookupItemIDs(string item,int count,IntPtr ids,out IntPtr names,out IntPtr errors)
        {
            names=errors=IntPtr.Zero;if(!Device.Online)return DaNative.Offline;
            if(item==null||!Device.Items.ContainsKey(item))return DaNative.Unknown;
            if(count<1||ids==IntPtr.Zero)return DaNative.Invalid;
            names=DaNative.Alloc(count,IntPtr.Size);errors=DaNative.Alloc(count,4);
            for(int k=0;k<count;k++)Marshal.WriteInt32(errors,k*4,UnknownProperty);
            return 1;
        }
        public void FindConnectionPoint(ref Guid iid,out IConnectionPoint point)
        {if(iid!=typeof(DaShutdown).GUID)throw new COMException("无此回调接口。",DaNative.NoConnection);point=this;}
        public void EnumConnectionPoints(out IEnumConnectionPoints points){points=null;throw new NotImplementedException();}
        public void GetConnectionInterface(out Guid iid){iid=typeof(DaShutdown).GUID;}
        public void GetConnectionPointContainer(out IConnectionPointContainer container){container=this;}
        public void EnumConnections(out IEnumConnections list){list=null;throw new NotImplementedException();}
        public void Advise(object unknown,out int cookie)
        {
            var sink=unknown as DaShutdown;
            if(sink==null)throw new COMException("需要 IOPCShutdown。",unchecked((int)0x80040202));
            lock(shutdown){if(!Device.Online)throw new COMException("设备已停止。",DaNative.Offline);
                cookie=++nextAdvice;shutdown.Add(cookie,sink);}
        }
        public void Unadvise(int cookie)
        {lock(shutdown)if(!shutdown.Remove(cookie))throw new COMException("无此订阅。",DaNative.NoConnection);}
        void SendShutdown()
        {
            DaShutdown[] clients;
            lock(shutdown){clients=shutdown.Values.ToArray();shutdown.Clear();}
            foreach(var callback in clients){
                var target=callback;ThreadPool.QueueUserWorkItem(delegate{
                    try{target.ShutdownRequest("FieldSim 设备已停止");}catch(Exception ex){Device.Log("异常","OPC DA 停止通知失败\r\n"+ex);}
                });
            }
        }
    }
}
