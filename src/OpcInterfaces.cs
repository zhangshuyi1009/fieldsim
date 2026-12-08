using System;
using System.Runtime.InteropServices;

namespace FieldSim
{
    // Vtable order and native layouts follow OPC Foundation opcda.idl and opccomn.idl.
    [ComVisible(true), Guid("00000001-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface DaFactory
    {
        [PreserveSig] int CreateInstance(IntPtr outer, ref Guid iid, out IntPtr result);
        [PreserveSig] int LockServer(int locked);
    }

    [ComVisible(true), Guid("39c13a4d-011e-11d0-9675-0020afd8adb3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface DaServerApi
    {
        [PreserveSig] int AddGroup([MarshalAs(UnmanagedType.LPWStr)] string name, int active, int rate, int client, IntPtr bias, IntPtr deadband, int locale, out int handle, out int revised, ref Guid iid, out IntPtr group);
        [PreserveSig] int GetErrorString(int code, int locale, [MarshalAs(UnmanagedType.LPWStr)] out string text);
        [PreserveSig] int GetGroupByName([MarshalAs(UnmanagedType.LPWStr)] string name, ref Guid iid, out IntPtr group);
        [PreserveSig] int GetStatus(out IntPtr status);
        [PreserveSig] int RemoveGroup(int handle, int force);
        [PreserveSig] int CreateGroupEnumerator(int scope, ref Guid iid, out IntPtr result);
    }

    [ComVisible(true), Guid("39c13a4f-011e-11d0-9675-0020afd8adb3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface DaBrowse
    {
        [PreserveSig] int QueryOrganization(out int kind);
        [PreserveSig] int ChangeBrowsePosition(int direction, [MarshalAs(UnmanagedType.LPWStr)] string where);
        [PreserveSig] int BrowseOPCItemIDs(int kind, [MarshalAs(UnmanagedType.LPWStr)] string pattern, short type, int rights, out IntPtr result);
        [PreserveSig] int GetItemID([MarshalAs(UnmanagedType.LPWStr)] string name, [MarshalAs(UnmanagedType.LPWStr)] out string item);
        [PreserveSig] int BrowseAccessPaths([MarshalAs(UnmanagedType.LPWStr)] string item, out IntPtr result);
    }

    [ComVisible(true), Guid("F31DFDE2-07B6-11D2-B2D8-0060083BA1FB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface DaCommon
    {
        [PreserveSig] int SetLocaleID(int locale);
        [PreserveSig] int GetLocaleID(out int locale);
        [PreserveSig] int QueryAvailableLocaleIDs(out int count, out IntPtr locales);
        [PreserveSig] int GetErrorString(int code, [MarshalAs(UnmanagedType.LPWStr)] out string text);
        [PreserveSig] int SetClientName([MarshalAs(UnmanagedType.LPWStr)] string name);
    }

    [ComVisible(true), Guid("39c13a50-011e-11d0-9675-0020afd8adb3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface DaState
    {
        [PreserveSig] int GetState(out int rate, out int active, [MarshalAs(UnmanagedType.LPWStr)] out string name, out int bias, out float deadband, out int locale, out int client, out int server);
        [PreserveSig] int SetState(IntPtr rate, out int revised, IntPtr active, IntPtr bias, IntPtr deadband, IntPtr locale, IntPtr client);
        [PreserveSig] int SetName([MarshalAs(UnmanagedType.LPWStr)] string name);
        [PreserveSig] int CloneGroup([MarshalAs(UnmanagedType.LPWStr)] string name, ref Guid iid, out IntPtr group);
    }

    [ComVisible(true), Guid("39c13a54-011e-11d0-9675-0020afd8adb3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface DaItems
    {
        [PreserveSig] int AddItems(int count, IntPtr defs, out IntPtr results, out IntPtr errors);
        [PreserveSig] int ValidateItems(int count, IntPtr defs, int blob, out IntPtr results, out IntPtr errors);
        [PreserveSig] int RemoveItems(int count, IntPtr handles, out IntPtr errors);
        [PreserveSig] int SetActiveState(int count, IntPtr handles, int active, out IntPtr errors);
        [PreserveSig] int SetClientHandles(int count, IntPtr handles, IntPtr clients, out IntPtr errors);
        [PreserveSig] int SetDatatypes(int count, IntPtr handles, IntPtr types, out IntPtr errors);
        [PreserveSig] int CreateEnumerator(ref Guid iid, out IntPtr result);
    }

    [ComVisible(true), Guid("39c13a52-011e-11d0-9675-0020afd8adb3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface DaSync
    {
        [PreserveSig] int Read(int source, int count, IntPtr handles, out IntPtr states, out IntPtr errors);
        [PreserveSig] int Write(int count, IntPtr handles, IntPtr values, out IntPtr errors);
    }

    [ComVisible(true), Guid("39c13a71-011e-11d0-9675-0020afd8adb3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface DaAsync
    {
        [PreserveSig] int Read(int count, IntPtr handles, int transaction, out int cancel, out IntPtr errors);
        [PreserveSig] int Write(int count, IntPtr handles, IntPtr values, int transaction, out int cancel, out IntPtr errors);
        [PreserveSig] int Refresh2(int source, int transaction, out int cancel);
        [PreserveSig] int Cancel2(int cancel);
        [PreserveSig] int SetEnable(int enable);
        [PreserveSig] int GetEnable(out int enable);
    }

    [ComVisible(true), Guid("39c13a70-011e-11d0-9675-0020afd8adb3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface DaSink
    {
        [PreserveSig] int OnDataChange(int transaction, int group, int masterQuality, int masterError, int count, IntPtr clients, IntPtr values, IntPtr qualities, IntPtr timestamps, IntPtr errors);
        [PreserveSig] int OnReadComplete(int transaction, int group, int masterQuality, int masterError, int count, IntPtr clients, IntPtr values, IntPtr qualities, IntPtr timestamps, IntPtr errors);
        [PreserveSig] int OnWriteComplete(int transaction, int group, int masterError, int count, IntPtr clients, IntPtr errors);
        [PreserveSig] int OnCancelComplete(int transaction, int group);
    }

    [ComVisible(true), Guid("39c13a72-011e-11d0-9675-0020afd8adb3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface DaProperties
    {
        [PreserveSig] int QueryAvailableProperties([MarshalAs(UnmanagedType.LPWStr)] string item, out int count, out IntPtr ids, out IntPtr descriptions, out IntPtr types);
        [PreserveSig] int GetItemProperties([MarshalAs(UnmanagedType.LPWStr)] string item, int count, IntPtr ids, out IntPtr values, out IntPtr errors);
        [PreserveSig] int LookupItemIDs([MarshalAs(UnmanagedType.LPWStr)] string item, int count, IntPtr ids, out IntPtr names, out IntPtr errors);
    }

    [ComVisible(true), Guid("F31DFDE1-07B6-11D2-B2D8-0060083BA1FB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface DaShutdown
    {
        void ShutdownRequest([MarshalAs(UnmanagedType.LPWStr)] string reason);
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct DaDefinition
    {
        internal IntPtr Path, Name;
        internal int Active, Client, BlobSize;
        internal IntPtr Blob;
        internal short Type, Reserved;
    }
    [StructLayout(LayoutKind.Sequential)]
    internal struct DaResult
    {
        internal int Handle;
        internal short Type, Reserved;
        internal int Rights, BlobSize;
        internal IntPtr Blob;
    }
    internal static class DaNative
    {
        internal const int Invalid = unchecked((int)0x80070057), Unsupported = unchecked((int)0x80004001),
            Unknown = unchecked((int)0xC0040007), BadType = unchecked((int)0xC0040004),
            BadHandle = unchecked((int)0xC0040001), Duplicate = unchecked((int)0xC004000C),
            Offline = unchecked((int)0x80010108), NoConnection = unchecked((int)0x80040200);
        internal static int VariantSize { get { return IntPtr.Size == 8 ? 24 : 16; } }
        internal static IntPtr Alloc(int count, int stride)
        {
            int size=checked(count*stride);
            var zeros=new byte[size]; IntPtr p=Marshal.AllocCoTaskMem(size); Marshal.Copy(zeros,0,p,size); return p;
        }
        internal static int Query(object obj, Guid iid, out IntPtr result)
        {
            IntPtr ptr=Marshal.GetIUnknownForObject(obj);
            try { return Marshal.QueryInterface(ptr,ref iid,out result); } finally { Marshal.Release(ptr); }
        }
        internal static string Message(int code)
        {
            switch(code) {
                case Unknown: return "未知 Item ID，请核对点位名称。";
                case BadType: return "数据类型或数值范围不匹配。";
                case BadHandle: return "点位或组句柄无效。";
                case Offline: return "OPC DA 设备已停止。";
                default: var ex=Marshal.GetExceptionForHR(code); return ex==null?"成功":ex.Message;
            }
        }
    }
}
