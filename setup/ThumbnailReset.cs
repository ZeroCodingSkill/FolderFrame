using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;

internal enum ResetResult { Skipped, Requested, Empty, Unavailable }

// Shared by Setup and the verified removal helper. No standalone purge verb.
// The caller checks the confirmed scope and the committed registration state.
internal static class ThumbnailReset {
    const string ClassId="{889900C3-59F3-4C2F-AE21-A409EA01E605}";
    const string Category=@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\VolumeCaches\Thumbnail Cache";
    const string ComPath=@"SOFTWARE\Classes\CLSID\"+ClassId;
    const int Ok=0,Nothing=1;
    const uint RefuseFlags=0x04|0x20|0x40; // remove handler, settings mode, low disk space
    [ComVisible(true),Guid("6E793361-73C6-11D0-8469-00AA00442901"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IProgress {
        [PreserveSig] int ScanProgress(ulong used,uint flags,IntPtr status);
        [PreserveSig] int PurgeProgress(ulong freed,ulong remaining,uint flags,IntPtr status);
    }
    [ComVisible(true),ClassInterface(ClassInterfaceType.None)]
    public sealed class Progress : IProgress {
        public int ScanProgress(ulong used,uint flags,IntPtr status)=>Ok;
        public int PurgeProgress(ulong freed,ulong remaining,uint flags,IntPtr status)=>Ok;
    }
    // IEmptyVolumeCache2 begins with the five methods of IEmptyVolumeCache.
    // Use the original Initialize, with flags=0, for normal interactive use.
    [ComImport,Guid("02B7E3BA-4DB3-11D2-B2D9-00C04F8EEC8C"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IThumbnailCategory {
        [PreserveSig] int Initialize(IntPtr key,[MarshalAs(UnmanagedType.LPWStr)] string volume,
            out IntPtr label,out IntPtr description,ref uint flags);
        [PreserveSig] int GetSpaceUsed(out ulong bytes,[MarshalAs(UnmanagedType.Interface)] IProgress progress);
        [PreserveSig] int Purge(ulong bytes,[MarshalAs(UnmanagedType.Interface)] IProgress progress);
        [PreserveSig] int ShowProperties(IntPtr owner);
        [PreserveSig] int Deactivate(out uint flags);
    }
    static bool Same(string a,string b)=>String.Equals(a,b,StringComparison.OrdinalIgnoreCase);
    static bool Trusted(RegistryKey category){
        if(category==null||!Same(category.GetValue("") as string,ClassId))return false;
        using(var id=WindowsIdentity.GetCurrent())
            if(id.IsSystem||new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator))return false;
        using(var user=Registry.CurrentUser.OpenSubKey(ComPath))
        using(var service=Registry.LocalMachine.OpenSubKey(ComPath+@"\InprocServer32"))
        using(var alias=Registry.LocalMachine.OpenSubKey(ComPath+@"\TreatAs")){
            var win=Path.Combine(Environment.SystemDirectory,"thumbcache.dll");
            return user==null&&alias==null&&Same(service?.GetValue("") as string,win)&&File.Exists(win);
        }
    }
    static ResetResult Visit(bool confirmed,out ulong bytes){
        bytes=0;
        using(var key=Registry.LocalMachine.OpenSubKey(Category,false)){
            if(!Trusted(key))return ResetResult.Unavailable;
            string root=Path.GetPathRoot(Environment.SystemDirectory);
            if(root==null||root.Length!=3||!Same(root,Path.GetPathRoot(Environment.GetFolderPath(
                    Environment.SpecialFolder.LocalApplicationData))))return ResetResult.Unavailable;
            var obj=Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid(ClassId),true));
            try{
                var handler=(IThumbnailCategory)obj;
                uint flags=0;
                IntPtr label=IntPtr.Zero,description=IntPtr.Zero;
                bool initialized=false;
                try{
                    int result=handler.Initialize(key.Handle.DangerousGetHandle(),root,out label,out description,ref flags);
                    if(result==Nothing)return ResetResult.Empty;
                    if(result!=Ok)return ResetResult.Unavailable;
                    initialized=true;
                    if((flags&RefuseFlags)!=0||label==IntPtr.Zero)return ResetResult.Unavailable;
                    var progress=new Progress();
                    int measured=handler.GetSpaceUsed(out bytes,progress);
                    if(measured==Nothing||(measured==Ok&&bytes==0))return ResetResult.Empty;
                    if(measured!=Ok)return ResetResult.Unavailable;
                    if(!confirmed)return ResetResult.Skipped;
                    // No other cleanup categories. No registry writes, files,
                    // subprocesses, process termination or fallback deletion.
                    // Request the whole category. A byte quota based on the
                    // earlier measurement can miss entries created in between.
                    return handler.Purge(ulong.MaxValue,progress)==Ok?ResetResult.Requested:ResetResult.Unavailable;
                }finally{
                    if(label!=IntPtr.Zero)Marshal.FreeCoTaskMem(label);
                    if(description!=IntPtr.Zero)Marshal.FreeCoTaskMem(description);
                    if(initialized)handler.Deactivate(out flags);
                    GC.KeepAlive(key);
                }
            }finally{
                if(Marshal.IsComObject(obj))Marshal.FinalReleaseComObject(obj);
            }
        }
    }
    internal static ResetResult Apply(){
        try{
            ulong bytes;
            return Visit(true,out bytes);
        }catch(Exception){return ResetResult.Unavailable;}
    }
}
internal sealed partial class Registration {
    // Called after the install has committed. Keep setup state separate from
    // cache maintenance. A refused cleanup never rolls back a valid update.
    internal ResetResult RefreshAfterConfirmation(bool enabled)=>RefreshCommitted(enabled,false);
    // Full removal can also be requested when the extension was already off.
    // In that case Ready alone does not prove that removal has committed.
    internal ResetResult RestoreRemovedPreviews()=>RefreshCommitted(false,true);
    ResetResult RefreshCommitted(bool enabled,bool removed){
        if(isolated)return ResetResult.Skipped;
        try{
            using(var change=new ChangeGuard(Bin)){
                var expected=enabled?InstallState.Registered:InstallState.Ready;
                if(State()!=expected||HasUpdateRecord())return ResetResult.Unavailable;
                if(enabled){
                    if(!CanRefresh(true)||!ProductOwned()||SettingsMissing())return ResetResult.Unavailable;
                    using(var receipt=user.OpenSubKey(Product))
                        if(!Same(Source,Value(receipt,"SettingsApp")))return ResetResult.Unavailable;
                }else if(Exists(user,Binding)||Exists(machine,Binding)||Exists(user,ClassPath))
                    return ResetResult.Unavailable;
                if(removed&&(Exists(user,Product)||Present(Helper)||Present(Dll)||AnyMenu()))
                    return ResetResult.Unavailable;
                var result=ThumbnailReset.Apply();
                // RemoveCore notified Explorer before cache cleanup. A view
                // opening in the gap may have read an old thumbnail.
                if(removed&&(result==ResetResult.Requested||result==ResetResult.Empty))Notify();
                return result;
            }
        }catch(Exception){return ResetResult.Unavailable;}
    }
}
