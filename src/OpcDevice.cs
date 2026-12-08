using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace FieldSim
{
    internal sealed class OpcDevice : IDisposable
    {
        internal const string Protocol="OPC DA";
        internal readonly DeviceConfig Config;
        internal readonly DeviceMemory Memory;
        internal readonly Dictionary<string,PointConfig> Items;
        internal readonly long Started=DateTime.UtcNow.ToFileTimeUtc();
        readonly EventLog journal;
        readonly ManualResetEvent stop=new ManualResetEvent(false);
        readonly List<WeakReference> sessions=new List<WeakReference>();
        Thread owner;
        OpcCatalog catalog;
        internal volatile bool Online;
        internal OpcDevice(DeviceConfig cfg, DeviceMemory memory, EventLog log)
        {
            Config=cfg; Memory=memory; journal=log;
            Items=cfg.Points.ToDictionary(p=>p.Name,StringComparer.OrdinalIgnoreCase);
        }
        internal static Guid ClassId(string id)
        {
            using(var hash=SHA256.Create()) return new Guid(hash.ComputeHash(Encoding.UTF8.GetBytes("FieldSim.OPC.DA/"+id)).Take(16).ToArray());
        }
        internal static string ProgId(string id) { return "FieldSim.DA.D"+ClassId(id).ToString("N").Substring(0,24); }
        internal void Log(string kind,string message) { journal.Add(Config.Name,kind,message); }
        internal DaServer Open()
        {
            lock(sessions){
                if(!Online)throw new COMException("设备已停止。",DaNative.Offline);
                var server=new DaServer(this); sessions.RemoveAll(w=>!w.IsAlive); sessions.Add(new WeakReference(server));
                Log("连接","OPC DA 客户端已连接 "+ProgId(Config.Id)); return server;
            }
        }
        internal int Connections { get { lock(sessions)return sessions.Count(w=>w.IsAlive); } }
        [DllImport("ole32.dll")] static extern int CoRegisterClassObject(ref Guid id,[MarshalAs(UnmanagedType.IUnknown)] object factory,int context,int flags,out int cookie);
        [DllImport("ole32.dll")] static extern int CoRevokeClassObject(int cookie);
        static void Put(RegistryKey root,string path,string value)
        {
            using(var key=root.CreateSubKey(path))key.SetValue("",value);
        }
        void Registration(bool add)
        {
            var name=ProgId(Config.Id); string cls=ClassId(Config.Id).ToString("B");
            var views=Environment.Is64BitOperatingSystem?new[]{RegistryView.Registry32,RegistryView.Registry64}:new[]{RegistryView.Registry32};
            foreach(var view in views)
            using(var user=RegistryKey.OpenBaseKey(RegistryHive.CurrentUser,view))
            using(var root=user.CreateSubKey(@"Software\Classes")){
                string key=@"CLSID\"+cls;
                if(add){
                    Put(root,key,Config.Name); Put(root,key+@"\ProgID",name);
                    Put(root,key+@"\LocalServer32","\""+System.Windows.Forms.Application.ExecutablePath+"\" --opc-embedding");
                    Put(root,key+@"\Implemented Categories\{63D5F432-CFE4-11D1-B2C8-0060083BA1FB}","");
                    Put(root,name,Config.Name); Put(root,name+@"\CLSID",cls);
                }else{
                    root.DeleteSubKeyTree(name,false);root.DeleteSubKeyTree(key,false);
                }
            }
        }
        internal void Start()
        {
            using(var proxy=Registry.ClassesRoot.OpenSubKey(@"Interface\{39c13a4d-011e-11d0-9675-0020afd8adb3}\ProxyStubClsid32"))
                if(proxy==null)throw new InvalidOperationException("请为 FieldSim 安装 32 位 OPC Classic Core Components（DA 代理/存根），然后重新启动设备。");
            Exception failure=null;
            using(var ready=new ManualResetEvent(false)){
                owner=new Thread(delegate(){
                    int cookie=0; bool registered=false;
                    try {
                        var id=ClassId(Config.Id);
                        Marshal.ThrowExceptionForHR(CoRegisterClassObject(ref id,new OpcFactory(this),4,1,out cookie));
                        registered=true; Registration(true); Online=true; ready.Set(); stop.WaitOne();
                    } catch(Exception ex){ failure=ex; ready.Set(); }
                    finally {
                        Online=false;
                        if(registered){
                            CoRevokeClassObject(cookie);
                            try { Registration(false); } catch(Exception ex){Log("异常","清理 OPC 注册信息失败\r\n"+ex);}
                        }
                    }
                });
                owner.IsBackground=true;owner.SetApartmentState(ApartmentState.MTA);owner.Start();ready.WaitOne();
            }
            if(failure!=null)throw new InvalidOperationException("OPC DA 注册失败。",failure);
            if(Config.OpcCatalogEnabled)catalog=OpcCatalog.Start(Config.Id);
            Log("设备","本机 OPC DA 已启动 · "+ProgId(Config.Id));
        }
        public void Dispose()
        {
            Online=false;stop.Set();if(owner!=null)owner.Join();stop.Dispose();
            lock(sessions){
                foreach(var w in sessions){var server=w.Target as DaServer;if(server!=null)server.Close();}
                sessions.Clear();
            }
            if(catalog!=null)catalog.Dispose();
            Log("设备","OPC DA 已停止");
        }
    }

    [ComVisible(true),ClassInterface(ClassInterfaceType.None)]
    public sealed class OpcFactory : DaFactory
    {
        readonly OpcDevice device;
        internal OpcFactory(OpcDevice device){this.device=device;}
        public int CreateInstance(IntPtr outer,ref Guid iid,out IntPtr result)
        {
            result=IntPtr.Zero;if(outer!=IntPtr.Zero)return unchecked((int)0x80040110);
            return device.Online?DaNative.Query(device.Open(),iid,out result):DaNative.Offline;
        }
        public int LockServer(int locked){return 0;}
    }

    [ComVisible(true),ClassInterface(ClassInterfaceType.None)]
    public sealed class DaStrings : IEnumString
    {
        readonly string[] items; int pos;
        internal DaStrings(IEnumerable<string> items){this.items=items.ToArray();}
        public int Next(int count,string[] values,IntPtr fetched)
        {
            int n=Math.Min(count,items.Length-pos);Array.Copy(items,pos,values,0,n);pos+=n;
            if(fetched!=IntPtr.Zero)Marshal.WriteInt32(fetched,n);return n==count?0:1;
        }
        public int Skip(int n){int skipped=Math.Min(n,items.Length-pos);pos+=skipped;return skipped==n?0:1;}
        public void Reset(){pos=0;}
        public void Clone(out IEnumString copy){copy=new DaStrings(items){pos=pos};}
        internal static int Make(IEnumerable<string> values,out IntPtr result)
        { result=Marshal.GetComInterfaceForObject(new DaStrings(values),typeof(IEnumString)); return 0; }
    }

    [ComVisible(true),ClassInterface(ClassInterfaceType.None)]
    public sealed partial class DaServer : DaServerApi,DaBrowse,DaCommon,DaProperties,IConnectionPointContainer,IConnectionPoint
    {
        internal readonly OpcDevice Device;
        readonly Dictionary<int,DaGroup> groups=new Dictionary<int,DaGroup>();
        int next,locale=System.Globalization.CultureInfo.CurrentCulture.LCID;
        internal DaServer(OpcDevice device){Device=device;}
        internal void Close()
        {
            lock(groups){foreach(var g in groups.Values)g.Close();groups.Clear();}
            SendShutdown();
        }
        public int AddGroup(string name,int active,int rate,int client,IntPtr bias,IntPtr deadband,int lcid,out int handle,out int revised,ref Guid iid,out IntPtr group)
        {
            group=IntPtr.Zero;handle=revised=0;if(!Device.Online)return DaNative.Offline;
            lock(groups){
                handle=++next;if(String.IsNullOrEmpty(name))name="Group"+handle;
                if(groups.Values.Any(g=>g.Name==name))return DaNative.Duplicate;
                var gnew=new DaGroup(this,handle,name,client,active!=0,rate,lcid);
                int hr=DaNative.Query(gnew,iid,out group);if(hr<0){gnew.Close();return hr;}
                groups.Add(handle,gnew);revised=gnew.Rate;
                return 0;
            }
        }
        public int GetErrorString(int code,int lcid,out string text){text=DaNative.Message(code);return 0;}
        public int GetGroupByName(string name,ref Guid iid,out IntPtr group)
        {
            group=IntPtr.Zero;lock(groups){var g=groups.Values.FirstOrDefault(x=>x.Name==name);return g==null?DaNative.Invalid:DaNative.Query(g,iid,out group);}
        }
        public int GetStatus(out IntPtr status)
        {
            status=DaNative.Alloc(1,IntPtr.Size==8?56:48);
            long now=DateTime.UtcNow.ToFileTimeUtc();Marshal.WriteInt64(status,Device.Started);Marshal.WriteInt64(status,8,now);
            Marshal.WriteInt64(status,16,now);Marshal.WriteInt32(status,24,Device.Online?1:4);
            lock(groups)Marshal.WriteInt32(status,28,groups.Count);Marshal.WriteInt32(status,32,-1);
            Marshal.WriteInt16(status,36,1);Marshal.WriteInt16(status,38,4);
            Marshal.WriteIntPtr(status,IntPtr.Size==8?48:44,Marshal.StringToCoTaskMemUni("FieldSim"));return 0;
        }
        internal int Rename(DaGroup group,string name)
        {
            if(String.IsNullOrWhiteSpace(name))return DaNative.Invalid;
            lock(groups){
                if(groups.Values.Any(g=>g!=group && g.Name==name))return DaNative.Duplicate;
                group.Name=name;return 0;
            }
        }
        public int RemoveGroup(int handle,int force)
        { lock(groups){DaGroup g;if(!groups.TryGetValue(handle,out g))return DaNative.BadHandle;g.Close();groups.Remove(handle);return 0;} }
        public int CreateGroupEnumerator(int scope,ref Guid iid,out IntPtr result)
        {
            result=IntPtr.Zero;if(iid!=typeof(IEnumString).GUID)return DaNative.Unsupported;
            lock(groups)return DaStrings.Make(groups.Values.Select(g=>g.Name),out result);
        }
        public int QueryOrganization(out int kind){kind=2;return 0;}
        public int ChangeBrowsePosition(int direction,string where){return direction==3 && String.IsNullOrEmpty(where)?0:DaNative.Invalid;}
        public int BrowseOPCItemIDs(int kind,string pattern,short type,int rights,out IntPtr result)
        {
            var values=Device.Items.Values.Where(p=>kind!=1 && (rights&~3)==0 && (type==0 || type==(p.IsAlarm?11:18)));
            if(!String.IsNullOrEmpty(pattern) && pattern!="*"){
                string expr="^"+Regex.Escape(pattern).Replace("\\*",".*").Replace("\\?",".")+"$";
                values=values.Where(p=>Regex.IsMatch(p.Name,expr,RegexOptions.IgnoreCase,TimeSpan.FromMilliseconds(200)));
            }
            return DaStrings.Make(values.Select(p=>p.Name),out result);
        }
        public int GetItemID(string name,out string item)
        { PointConfig p;item=null;if(name==null||!Device.Items.TryGetValue(name,out p))return DaNative.Unknown;item=p.Name;return 0; }
        public int BrowseAccessPaths(string item,out IntPtr result){return DaStrings.Make(new string[0],out result);}
        public int SetLocaleID(int id){locale=id;return 0;}
        public int GetLocaleID(out int id){id=locale;return 0;}
        public int QueryAvailableLocaleIDs(out int count,out IntPtr ids){count=1;ids=DaNative.Alloc(1,4);Marshal.WriteInt32(ids,locale);return 0;}
        public int GetErrorString(int code,out string text){text=DaNative.Message(code);return 0;}
        public int SetClientName(string name){Device.Log("连接","OPC DA 客户端名称："+name);return 0;}
    }
}
