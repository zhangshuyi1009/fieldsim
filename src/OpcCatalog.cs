using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading;
using System.Security.AccessControl;
using Microsoft.Win32;

namespace FieldSim
{
    // OPCEnum runs as a service and reads the machine category catalog.
    // Activation stays in the interactive user's COM registration.
    internal sealed class OpcCatalog : IDisposable
    {
        readonly EventWaitHandle stop;
        readonly Process helper;
        OpcCatalog(EventWaitHandle stop,Process helper){this.stop=stop;this.helper=helper;}
        internal static OpcCatalog Start(string deviceId)
        {
            Guid id;
            if(!Guid.TryParseExact(deviceId,"N",out id))throw new InvalidOperationException("OPC 设备标识无效。");
            string nonce=Guid.NewGuid().ToString("N"),prefix=@"Local\FieldSim.Opc."+nonce;
            using(var parent=Process.GetCurrentProcess())
            using(var ready=AliasLease.Event(prefix+".Ready")){
                var stop=AliasLease.Event(prefix+".Stop");Process helper=null;
                try{
                    string args=String.Format("--opc-catalog {0} {1} {2} {3}",deviceId,parent.Id,parent.StartTime.ToUniversalTime().Ticks,nonce);
                    helper=Process.Start(new ProcessStartInfo(typeof(OpcCatalog).Assembly.Location,args){
                        Verb="runas",UseShellExecute=true,WindowStyle=ProcessWindowStyle.Hidden});
                    var clock=Stopwatch.StartNew();
                    while(!ready.WaitOne(100)){
                        if(helper.HasExited)throw new Win32Exception(helper.ExitCode,"OPCEnum 目录注册失败，Windows 错误码 "+helper.ExitCode+"。");
                        if(clock.ElapsedMilliseconds>15000)throw new TimeoutException("等待 OPCEnum 目录注册超时。");
                    }
                    return new OpcCatalog(stop,helper);
                }catch{stop.Set();stop.Dispose();if(helper!=null)helper.Dispose();throw;}
            }
        }
        public void Dispose()
        {
            using(stop)using(helper){
                stop.Set();if(!helper.WaitForExit(5000))throw new TimeoutException("OPCEnum 目录正在释放。");
                if(helper.ExitCode!=0)throw new Win32Exception(helper.ExitCode);
            }
        }
        internal static void SetEntries(RegistryKey root,string id,string token,bool add)
        {
            string name=OpcDevice.ProgId(id),cls=OpcDevice.ClassId(id).ToString("B");
            string path=@"CLSID\"+cls;
            foreach(string key in new[]{path,name}){
                if(add){
                    using(var existing=root.OpenSubKey(key))
                        if(existing!=null && !Object.Equals(existing.GetValue("FieldSimLease"),token))
                            throw new InvalidOperationException("此 OPC 服务器标识已被占用。");
                    using(var reg=root.CreateSubKey(key)){
                        reg.SetValue("FieldSimLease",token);reg.SetValue("",name);
                        if(key==path){
                            using(var cat=reg.CreateSubKey(@"Implemented Categories\{63D5F432-CFE4-11D1-B2C8-0060083BA1FB}")){}
                            using(var prog=reg.CreateSubKey("ProgID"))prog.SetValue("",name);
                        }else using(var link=reg.CreateSubKey("CLSID"))link.SetValue("",cls);
                    }
                }else{
                    bool owned;
                    using(var reg=root.OpenSubKey(key))owned=reg!=null && Object.Equals(reg.GetValue("FieldSimLease"),token);
                    if(owned)root.DeleteSubKeyTree(key,false);
                }
            }
        }
        static void Apply(string id,string nonce,bool add)
        {
            var views=Environment.Is64BitOperatingSystem?new[]{RegistryView.Registry32,RegistryView.Registry64}:new[]{RegistryView.Registry32};
            foreach(var view in views)
                using(var machine=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,view))
                using(var root=machine.OpenSubKey(@"Software\Classes",true))SetEntries(root,id,nonce,add);
        }
        internal static int Run(string[] args)
        {
            Guid id,nonce;int pid;long ticks;
            if(args.Length!=5 || !Guid.TryParseExact(args[1],"N",out id)||!Int32.TryParse(args[2],out pid)||
                !Int64.TryParse(args[3],out ticks)||!Guid.TryParseExact(args[4],"N",out nonce))return 87;
            string prefix=@"Local\FieldSim.Opc."+nonce.ToString("N");
            try{
                using(var parent=Process.GetProcessById(pid))using(var me=Process.GetCurrentProcess()){
                    if(parent.Id==me.Id || parent.SessionId!=me.SessionId || parent.StartTime.ToUniversalTime().Ticks!=ticks ||
                        !String.Equals(parent.MainModule.FileName,me.MainModule.FileName,StringComparison.OrdinalIgnoreCase))return 5;
                    using(var stop=EventWaitHandle.OpenExisting(prefix+".Stop",EventWaitHandleRights.Synchronize))
                    using(var ready=EventWaitHandle.OpenExisting(prefix+".Ready",EventWaitHandleRights.Modify)){
                        if(stop.WaitOne(0)||parent.HasExited)return 1223;
                        try { Apply(args[1],args[4],true);ready.Set();while(!stop.WaitOne(250) && !parent.HasExited){} }
                        finally { Apply(args[1],args[4],false); }
                    }
                }
                return 0;
            }catch(Win32Exception ex){return ex.NativeErrorCode;}catch(UnauthorizedAccessException){return 5;}
            catch(InvalidOperationException){return 183;}catch(Exception){return 87;}
        }
    }
}
