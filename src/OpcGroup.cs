using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Threading;

namespace FieldSim
{
    [ComVisible(true),ClassInterface(ClassInterfaceType.None)]
    public sealed class DaGroup : DaState,DaItems,DaSync,DaAsync,IConnectionPointContainer,IConnectionPoint
    {
        sealed class Item
        {
            internal int Client; internal short Type; internal bool Active;
            internal PointConfig Point; internal ushort? Last;
        }
        sealed class Sample
        {
            internal int Client, Error; internal object Value; internal short Quality;
        }
        readonly DaServer server;
        readonly Dictionary<int,Item> items=new Dictionary<int,Item>();
        readonly Dictionary<int,int> pending=new Dictionary<int,int>();
        readonly int handle;
        internal string Name;
        internal int Rate;
        int client,locale,next,sequence,advice;
        bool active,enabled=true,closed;
        DaSink sink; Timer timer;
        internal DaGroup(DaServer server,int handle,string name,int client,bool active,int rate,int locale)
        {
            this.server=server;this.handle=handle;Name=name;this.client=client;this.active=active;
            Rate=Math.Max(100,rate);this.locale=locale;
        }
        internal void Close(){lock(items){closed=true;Disconnect();items.Clear();}}
        void Disconnect(){sink=null;pending.Clear();if(timer!=null){timer.Dispose();timer=null;}}
        bool Online { get { return !closed && server.Device.Online; } }
        public int GetState(out int rate,out int on,out string name,out int bias,out float deadband,out int lcid,out int clientHandle,out int serverHandle)
        { lock(items){rate=Rate;on=active?1:0;name=Name;bias=0;deadband=0;lcid=locale;clientHandle=client;serverHandle=handle;return Online?0:DaNative.Offline;} }
        public int SetState(IntPtr rate,out int revised,IntPtr on,IntPtr bias,IntPtr deadband,IntPtr lcid,IntPtr clientHandle)
        {
            lock(items){
                if(rate!=IntPtr.Zero){Rate=Math.Max(100,Marshal.ReadInt32(rate));if(timer!=null)timer.Change(Rate,Rate);}
                revised=Rate;if(on!=IntPtr.Zero){active=Marshal.ReadInt32(on)!=0;foreach(var i in items.Values)i.Last=null;}
                if(lcid!=IntPtr.Zero)locale=Marshal.ReadInt32(lcid);
                if(clientHandle!=IntPtr.Zero)client=Marshal.ReadInt32(clientHandle);return Online?0:DaNative.Offline;
            }
        }
        public int SetName(string name){return server.Rename(this,name);}
        public int CloneGroup(string name,ref Guid iid,out IntPtr group){group=IntPtr.Zero;return DaNative.Unsupported;}
        static bool CanReadAs(short type){return type==0||type==2||type==3||type==4||type==5||type==11||type==17||type==18||type==19;}
        int Define(int count,IntPtr defs,bool add,out IntPtr results,out IntPtr errors)
        {
            results=errors=IntPtr.Zero;if(!Online)return DaNative.Offline;
            if(count<1||defs==IntPtr.Zero)return DaNative.Invalid;
            int stride=Marshal.SizeOf(typeof(DaResult)),input=Marshal.SizeOf(typeof(DaDefinition)),hr=0;
            results=DaNative.Alloc(count,stride);errors=DaNative.Alloc(count,4);
            lock(items)for(int k=0;k<count;k++){
                var d=(DaDefinition)Marshal.PtrToStructure(defs+k*input,typeof(DaDefinition));
                var name=Marshal.PtrToStringUni(d.Name)??"";PointConfig point;
                int err=0;
                if(!server.Device.Items.TryGetValue(name,out point))err=DaNative.Unknown;
                else if(!CanReadAs(d.Type))err=DaNative.BadType;
                else if(!String.IsNullOrEmpty(Marshal.PtrToStringUni(d.Path)))err=DaNative.Invalid;
                if(err!=0){
                    Marshal.WriteInt32(errors,k*4,err);hr=1;
                    server.Device.Log("异常","OPC DA 添加点位「"+name+"」 HRESULT 0x"+err.ToString("X8")+" · "+DaNative.Message(err));continue;
                }
                int id=add?++next:0;
                if(add)items.Add(id,new Item{Client=d.Client,Type=d.Type,Active=d.Active!=0,Point=point});
                Marshal.StructureToPtr(new DaResult{Handle=id,Type=(short)(point.IsAlarm?11:18),Rights=3},results+k*stride,false);
            }
            return hr;
        }
        public int AddItems(int count,IntPtr defs,out IntPtr results,out IntPtr errors){return Define(count,defs,true,out results,out errors);}
        public int ValidateItems(int count,IntPtr defs,int blob,out IntPtr results,out IntPtr errors){return Define(count,defs,false,out results,out errors);}
        int Each(int count,IntPtr handles,Func<int,int,Item,int> action,out IntPtr errors)
        {
            errors=IntPtr.Zero;if(!Online)return DaNative.Offline;
            if(count<1||handles==IntPtr.Zero)return DaNative.Invalid;
            errors=DaNative.Alloc(count,4);int hr=0;
            lock(items)for(int k=0;k<count;k++){
                int id=Marshal.ReadInt32(handles,k*4);Item item;
                int err=items.TryGetValue(id,out item)?action(k,id,item):DaNative.BadHandle;
                if(err<0){
                    Marshal.WriteInt32(errors,k*4,err);hr=1;
                    server.Device.Log("异常","OPC DA · "+(item==null?"句柄 "+id:item.Point.Name)+" · HRESULT 0x"+err.ToString("X8")+" · "+DaNative.Message(err));
                }
            }
            return hr;
        }
        public int RemoveItems(int n,IntPtr h,out IntPtr e){return Each(n,h,(k,id,i)=>{items.Remove(id);return 0;},out e);}
        public int SetActiveState(int n,IntPtr h,int on,out IntPtr e){return Each(n,h,(k,id,i)=>{i.Active=on!=0;i.Last=null;return 0;},out e);}
        public int SetClientHandles(int n,IntPtr h,IntPtr clients,out IntPtr e){return Each(n,h,(k,id,i)=>{i.Client=Marshal.ReadInt32(clients,k*4);return 0;},out e);}
        public int SetDatatypes(int n,IntPtr h,IntPtr types,out IntPtr e)
        {return Each(n,h,(k,id,i)=>{short t=Marshal.ReadInt16(types,k*2);if(!CanReadAs(t))return DaNative.BadType;i.Type=t;i.Last=null;return 0;},out e);}
        public int CreateEnumerator(ref Guid iid,out IntPtr obj){obj=IntPtr.Zero;return DaNative.Unsupported;}

        static object ConvertValue(Item item,ushort value)
        {
            switch(item.Type){
                case 2: return checked((short)value);
                case 3: return (int)value;
                case 4: return (float)value;
                case 5: return (double)value;
                case 11:return value!=0;
                case 17:return checked((byte)value);
                case 18:return value;
                case 19:return (uint)value;
                default:return item.Point.IsAlarm?(object)(value!=0):value;
            }
        }
        Sample Snapshot(Item i,bool cache,bool changedOnly)
        {
            var sample=new Sample{Client=i.Client};ushort value;
            if(!server.Device.Memory.TryReadPoint(i.Point,out value)){sample.Error=DaNative.BadHandle;return sample;}
            if(changedOnly && i.Last==value)return null;
            if(changedOnly)i.Last=value;
            try{sample.Value=ConvertValue(i,value);sample.Quality=(short)(cache && (!active||!i.Active)?0x1c:0xc0);}
            catch(OverflowException){sample.Error=DaNative.BadType;}
            return sample;
        }
        public int Read(int source,int count,IntPtr handles,out IntPtr states,out IntPtr errors)
        {
            states=errors=IntPtr.Zero;if(!Online)return DaNative.Offline;
            if((source!=1 && source!=2)||count<1||handles==IntPtr.Zero)return DaNative.Invalid;
            int stride=16+DaNative.VariantSize;IntPtr data=DaNative.Alloc(count,stride);
            int hr=Each(count,handles,(k,id,i)=>{
                var sample=Snapshot(i,source==1,false);var p=data+k*stride;
                Marshal.WriteInt32(p,sample.Client);Marshal.WriteInt64(p,4,DateTime.UtcNow.ToFileTimeUtc());
                Marshal.WriteInt16(p,12,sample.Quality);Marshal.GetNativeVariantForObject(sample.Value,p+16);return sample.Error;
            },out errors);
            if(hr<0)Marshal.FreeCoTaskMem(data);else {
                states=data;server.Device.Log("通信","OPC DA 同步读取组「"+Name+"」，请求 "+count+" 项。");
            }
            return hr;
        }
        int WriteValue(Item i,object value)
        {
            if(value==null || value is string || value is DateTime)return DaNative.BadType;
            ushort result;
            try{
                decimal n=value is bool?((bool)value?1:0):Convert.ToDecimal(value);
                if(i.Point.IsAlarm && n==-1)n=1;
                if(n<0||n>(i.Point.IsAlarm?1:65535)||n!=Decimal.Truncate(n))return DaNative.BadType;
                result=(ushort)n;
            }catch(Exception){return DaNative.BadType;}
            if(!server.Device.Memory.TryWritePoint(i.Point,result))return DaNative.BadHandle;
            server.Device.Log("通信","OPC DA 写入 "+i.Point.Name+" = "+(i.Point.IsAlarm?(result!=0).ToString():result.ToString()));return 0;
        }
        public int Write(int n,IntPtr h,IntPtr values,out IntPtr e)
        {return Each(n,h,(k,id,i)=>WriteValue(i,Marshal.GetObjectForNativeVariant(values+k*DaNative.VariantSize)),out e);}

        public void FindConnectionPoint(ref Guid iid,out IConnectionPoint point)
        {if(iid!=typeof(DaSink).GUID)throw new COMException("无此回调接口",DaNative.NoConnection);point=this;}
        public void EnumConnectionPoints(out IEnumConnectionPoints points){points=null;throw new NotImplementedException();}
        public void GetConnectionInterface(out Guid iid){iid=typeof(DaSink).GUID;}
        public void GetConnectionPointContainer(out IConnectionPointContainer parent){parent=this;}
        public void EnumConnections(out IEnumConnections values){values=null;throw new NotImplementedException();}
        public void Advise(object unknown,out int cookie)
        {
            var callback=unknown as DaSink;
            if(callback==null)throw new COMException("需要 IOPCDataCallback。",unchecked((int)0x80040202));
            lock(items){
                if(!Online)throw new COMException("设备已停止。",DaNative.Offline);
                if(sink!=null)throw new COMException("组已存在订阅。",unchecked((int)0x80040201));
                sink=callback;cookie=++advice;foreach(var i in items.Values)i.Last=null;
                timer=new Timer(PollWeak,new WeakReference(this),Rate,Rate);
            }
        }
        public void Unadvise(int cookie){lock(items){if(cookie!=advice||sink==null)throw new COMException("无此订阅。",DaNative.NoConnection);Disconnect();}}
        int polling;
        static void PollWeak(object reference)
        {
            var group=((WeakReference)reference).Target as DaGroup;
            if(group!=null)group.Poll();
        }
        void Poll()
        {
            if(Interlocked.Exchange(ref polling,1)!=0)return;
            try{
                DaSink target;Sample[] samples;
                lock(items){
                    if(!Online||!enabled||!active||sink==null)return;target=sink;
                    samples=items.Values.Where(i=>i.Active).Select(i=>Snapshot(i,false,true)).Where(x=>x!=null).ToArray();
                }
                Notify(target,0,0,samples);
            }finally{Interlocked.Exchange(ref polling,0);}
        }
        // Only fixed-width numeric and BOOL variants are produced here.
        void Notify(DaSink target,int op,int transaction,Sample[] samples)
        {
            if(samples.Length==0 || !Online)return;
            int n=samples.Length,variant=DaNative.VariantSize;
            IntPtr clients=DaNative.Alloc(n,4),values=DaNative.Alloc(n,variant),qualities=DaNative.Alloc(n,2),
                times=DaNative.Alloc(n,8),errors=DaNative.Alloc(n,4);
            try{
                long now=DateTime.UtcNow.ToFileTimeUtc();int master=0,quality=0;
                for(int k=0;k<n;k++){
                    var s=samples[k];Marshal.WriteInt32(clients,k*4,s.Client);Marshal.WriteInt32(errors,k*4,s.Error);
                    Marshal.WriteInt16(qualities,k*2,s.Quality);Marshal.WriteInt64(times,k*8,now);
                    Marshal.GetNativeVariantForObject(s.Value,values+k*variant);if(s.Error<0)master=1;if(s.Quality!=0xc0)quality=1;
                }
                int hr=op==2?target.OnWriteComplete(transaction,client,master,n,clients,errors):
                    op==1?target.OnReadComplete(transaction,client,quality,master,n,clients,values,qualities,times,errors):
                    target.OnDataChange(transaction,client,quality,master,n,clients,values,qualities,times,errors);
                Marshal.ThrowExceptionForHR(hr);
            }catch(Exception ex){
                server.Device.Log("异常","OPC DA 数据回调失败\r\n"+ex);
                lock(items)if(ReferenceEquals(sink,target))Disconnect();
            }finally{foreach(var p in new[]{clients,values,qualities,times,errors})Marshal.FreeCoTaskMem(p);}
        }
        int Queue(int transaction,Action<DaSink> operation,out int cancel)
        {
            cancel=0;
            lock(items){
                if(!Online)return DaNative.Offline;
                if(sink==null)return DaNative.NoConnection;
                int id=++sequence;cancel=id;pending.Add(id,transaction);
                ThreadPool.QueueUserWorkItem(delegate{
                    DaSink target;lock(items){if(!pending.Remove(id)||sink==null||!Online)return;target=sink;}
                    try{operation(target);}catch(Exception ex){server.Device.Log("异常","OPC DA 异步操作失败\r\n"+ex);}
                });return 0;
            }
        }
        int Async(int n,IntPtr h,IntPtr values,int transaction,bool write,out int cancel,out IntPtr errors)
        {
            cancel=0;errors=IntPtr.Zero;
            lock(items){
                if(sink==null)return DaNative.NoConnection;
                var requests=new List<KeyValuePair<Item,object>>();
                int hr=Each(n,h,(k,id,i)=>{requests.Add(new KeyValuePair<Item,object>(i,write?Marshal.GetObjectForNativeVariant(values+k*DaNative.VariantSize):null));return 0;},out errors);
                if(hr<0 || requests.Count==0)return hr;
                int queued=Queue(transaction,delegate(DaSink target){
                    Sample[] samples; lock(items){
                        if(!Online)return;
                        samples=requests.Select(r=>write?new Sample{Client=r.Key.Client,Error=WriteValue(r.Key,r.Value)}:Snapshot(r.Key,false,false)).ToArray();
                    }
                    Notify(target,write?2:1,transaction,samples);
                },out cancel);
                return queued<0?queued:hr;
            }
        }
        int DaAsync.Read(int n,IntPtr h,int transaction,out int cancel,out IntPtr errors){return Async(n,h,IntPtr.Zero,transaction,false,out cancel,out errors);}
        int DaAsync.Write(int n,IntPtr h,IntPtr values,int transaction,out int cancel,out IntPtr errors){return Async(n,h,values,transaction,true,out cancel,out errors);}
        public int Refresh2(int source,int transaction,out int cancel)
        {
            cancel=0;if(source!=1&&source!=2)return DaNative.Invalid;
            lock(items){
                if(!active||!items.Values.Any(i=>i.Active))return DaNative.Invalid;
                return Queue(transaction,delegate(DaSink target){
                    Sample[] samples;lock(items)samples=items.Values.Where(i=>i.Active).Select(i=>Snapshot(i,false,false)).ToArray();
                    Notify(target,0,transaction,samples);
                },out cancel);
            }
        }
        public int Cancel2(int cancel)
        {
            DaSink target;int transaction;
            lock(items){if(!pending.TryGetValue(cancel,out transaction))return DaNative.Invalid;pending.Remove(cancel);target=sink;}
            return target.OnCancelComplete(transaction,client);
        }
        public int SetEnable(int on){lock(items){enabled=on!=0;if(enabled)foreach(var i in items.Values)i.Last=null;}return 0;}
        public int GetEnable(out int on){on=enabled?1:0;return 0;}
    }
}
