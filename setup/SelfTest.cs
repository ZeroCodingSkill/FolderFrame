#if DEBUG
using System;
using System.IO;
using System.Globalization;
using System.Reflection;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;

// Only called by --test. Never passes a live registry key to Registration.
internal static class SelfTest {
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode)]
    static extern int RegLoadAppKey(string file,out SafeRegistryHandle key,int access,int options,int reserved);
    static bool Has(RegistryKey root,string path){
        using(var key=root.OpenSubKey(path))return key!=null;
    }
    static string Read(RegistryKey root,string path,string name=""){
        using(var key=root.OpenSubKey(path))return key?.GetValue(name) as string;
    }
    static bool Blocked(Registration r){
        try{r.Install();return false;}catch(InvalidOperationException){return true;}
    }
    static bool MenusCorrect(RegistryKey user,bool on){
        var ids=Registration.ShellIds(Registration.BuildVersion);
        foreach(var ext in Registration.MediaExtensions){
            var key=Registration.FileMenu+ext+Registration.UseCover;
            if(Has(user,key)!=on)return false;
            if(on&&(Read(user,key,"MUIVerb")!="Use as folder cover"||
                Read(user,key,"ExplorerCommandHandler")!=ids[1]||
                Read(user,key,"MultiSelectModel")!="Single"||Read(user,key,"NeverDefault")!=""))return false;
        }
        foreach(var ext in new[]{".pdf",".txt",".docx",".lnk",".exe"})
            if(Has(user,Registration.FileMenu+ext+Registration.UseCover))return false;
        foreach(var n in new[]{"Hide","Show","Automatic"})
            if(Has(user,Registration.DirectoryMenu+n)!=on)return false;
        foreach(var id in new[]{ids[1],ids[2],ids[3],ids[4]})
            if(Has(user,@"Software\Classes\CLSID\"+id)!=on)return false;
        return true;
    }
    internal static int Verify(){
        string temp=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"FF-"+Guid.NewGuid().ToString("N"))).FullName;
        string hive=Path.Combine(temp,"mock.hiv");
        try{
            SafeRegistryHandle handle;
            if(RegLoadAppKey(hive,out handle,0xF003F,1,0)!=0)return 2;
            using(handle)using(var root=RegistryKey.FromHandle(handle))
            using(var user=root.CreateSubKey("user"))using(var machine=root.CreateSubKey("machine")){
                var r=new Registration(user,machine,temp,true);
                try{return VerifySettings(r,user,machine);}
                finally{
                    // Only created test files and empty test directories are removed.
                    if(File.Exists(r.Dll))File.Delete(r.Dll);
                    if(File.Exists(r.Helper))File.Delete(r.Helper);
                    foreach(var dir in new[]{Path.GetDirectoryName(r.Dll),Path.Combine(temp,"FolderFrame")})
                        if(Directory.Exists(dir)&&Directory.GetFileSystemEntries(dir).Length==0)Directory.Delete(dir);
                }
            }
        }finally{
            foreach(var file in new[]{hive,hive+".LOG1",hive+".LOG2"})File.Delete(file);
            if(Directory.GetFileSystemEntries(temp).Length==0)Directory.Delete(temp);
        }
    }
    static int VerifySettings(Registration r,RegistryKey user,RegistryKey machine){
        string cls=r.ClassPath,bind=Registration.Binding;
        var names=Assembly.GetExecutingAssembly().GetManifestResourceNames();
        if(Array.IndexOf(names,Registration.ProviderDll)<0||Array.Exists(names,n=>n.EndsWith(".dll")&&n!=Registration.ProviderDll))return 3;
        CultureInfo.CurrentUICulture=new CultureInfo("ko-KR");
        if(r.State()!=InstallState.Ready||r.Language()!="en"||!Setup.VerifyLanguage(r)||Has(user,bind)||Has(user,cls)||File.Exists(r.Dll))return 4;
        Setup.VerifyInteractions(r);
        if(Has(user,Registration.Product)||File.Exists(r.Helper)||Has(user,@"Software\FolderFrame"))return 25;
        try{r.Install(()=>{throw new IOException("first install interrupted");});return 26;}catch(IOException){}
        if(Has(user,Registration.Product)||File.Exists(r.Helper)||Has(user,bind)||Has(user,cls)||
           File.Exists(r.Dll)||!MenusCorrect(user,false))return 27;
        r.Install();
        if(!MenusCorrect(user,true)||r.State()!=InstallState.Registered||!File.Exists(r.Dll)||Read(user,bind)!=r.Id||
           Read(user,cls,"LibraryCatalog")!=null||Read(user,r.Server)!=r.Dll||
           Read(user,r.Server,"ThreadingModel")!="Apartment"||Has(user,Registration.LegacyNode)||
           Has(user,Registration.LegacyClass)||Has(user,cls+@"\ShellFolder"))return 5;
        using(var handler=user.OpenSubKey(cls,true)){
            if(handler.GetValueKind(Registration.ItemMode)!=RegistryValueKind.DWord||
               !object.Equals(handler.GetValue(Registration.ItemMode),1))return 30;
            handler.DeleteValue(Registration.ItemMode);
            if(r.State()!=InstallState.Repair)return 31;
            handler.SetValue(Registration.ItemMode,"1");
            if(r.State()!=InstallState.Conflict)return 32;
            handler.SetValue(Registration.ItemMode,1);
        }
        if(Has(user,@"Software\Classes\CLSID\{E357FCCD-A995-4576-B01F-234630154E96}"))return 33;
        using(var key=user.OpenSubKey(bind))if(key.GetValue(Registration.ItemMode)!=null)return 34;
        if(r.State()!=InstallState.Registered)return 35;
        var stamp=File.GetLastWriteTimeUtc(r.Dll);
        if(!r.CanRefresh(true)||r.CanRefresh(false)||!RefreshWorker.HasEntryPoint(r))return 20;
        if(!Setup.VerifyLanguage(r)||!MenusCorrect(user,true)||r.State()!=InstallState.Registered||File.GetLastWriteTimeUtc(r.Dll)!=stamp)return 6;
        r.Install();
        int refreshed=0;
        Action inspect=()=>{if(r.CanRefresh(false)&&!r.CanRefresh(true)&&!Has(user,bind)&&!Has(user,cls))++refreshed;};
        if(!r.Remove(inspect)||Has(user,bind)||Has(user,cls)||File.Exists(r.Dll)||!r.Remove(inspect)||
           refreshed!=1||r.CanRefresh(false)||r.CanRefresh(true)||!MenusCorrect(user,false))return 7;
        var videoKey=Registration.FileMenu+".mp4"+Registration.UseCover;
        foreach(var key in new[]{bind,cls,videoKey,Registration.DirectoryMenu+"Show",@"Software\Classes\CLSID\"+r.PinId}){
            foreach(var root in new[]{machine,user}){
                using(var foreign=root.CreateSubKey(key))foreign.SetValue("","Some other program");
                Setup.VerifyBlocked(r);
                if(!Blocked(r))return 8;
                r.Remove();
                if(Read(root,key)!="Some other program"||File.Exists(r.Dll))return 8;
                root.DeleteSubKey(key);
            }
        }
        // Fail after the DLL and class exist. Neither must remain.
        try{r.Install(()=>{throw new IOException("synthetic failure");});return 9;}catch(IOException){}
        if(Has(user,bind)||Has(user,cls)||File.Exists(r.Dll)||!MenusCorrect(user,false))return 11;
        try{
            r.Install(()=>{using(var foreign=user.CreateSubKey(bind))foreign.SetValue("","Late writer");});
            return 12;
        }catch(InvalidOperationException){}
        if(Read(user,bind)!="Late writer"||Has(user,cls)||File.Exists(r.Dll)||!MenusCorrect(user,false))return 13;
        user.DeleteSubKey(bind);
        r.Install();
        using(var replacement=user.OpenSubKey(bind,true))replacement.SetValue("","New handler");
        if(!r.Remove()||Read(user,bind)!="New handler"||Has(user,cls)||File.Exists(r.Dll))return 14;
        user.DeleteSubKey(bind);
        using(var old=user.CreateSubKey(Registration.LegacyNode))old.SetValue("Owner","FolderFrame.View.0.3");
        Setup.VerifyBlocked(r);
        if(r.State()!=InstallState.Previous||!Blocked(r)||Has(user,bind)||Has(user,cls))return 15;
        user.DeleteSubKey(Registration.LegacyNode);
        using(var old=user.CreateSubKey(cls))old.SetValue("Owner","FolderFrame.Explorer.0.4");
        if(r.State()!=InstallState.Previous||!Blocked(r)||r.Removable())return 21;
        user.DeleteSubKey(cls);
        using(var old=user.CreateSubKey(cls))old.SetValue("Owner","FolderFrame.Explorer.0.5");
        if(r.State()!=InstallState.Previous||!Blocked(r)||r.Uninstall())return 28;
        user.DeleteSubKey(cls);
        r.Install();
        using(var edited=user.OpenSubKey(videoKey,true))edited.SetValue("MUIVerb","Edited externally");
        if(r.State()!=InstallState.Conflict||r.Remove()||Read(user,videoKey,"MUIVerb")!="Edited externally"||
            !File.Exists(r.Dll)||Has(user,bind))return 22;
        user.DeleteSubKey(videoKey);
        if(!r.Remove()||!MenusCorrect(user,false)||File.Exists(r.Dll))return 23;
        r.Install();
        user.DeleteSubKey(videoKey);
        if(r.State()!=InstallState.Repair||!r.Remove()||!MenusCorrect(user,false))return 24;
        r.Install();
        File.WriteAllText(r.Dll,"different file");
        if(r.Remove()||!File.Exists(r.Dll)||File.ReadAllText(r.Dll)!="different file"||!Blocked(r))return 16;
        File.Delete(r.Dll);
        r.Install();
        using(var busy=new FileStream(r.Dll,FileMode.Open,FileAccess.Read,FileShare.Read)){
            if(r.Remove()||Has(user,cls)||Has(user,bind)||!File.Exists(r.Dll))return 17;
        }
        if(!r.Removable()||!r.Remove()||File.Exists(r.Dll))return 18;
        r.SetLanguage("ko");
        if(r.Language()!="ko"||Has(user,cls)||Has(user,bind))return 19;
        r.SetLanguage("en");
        if(!r.ProductOwned()||!r.Uninstall()||File.Exists(r.Helper)||Has(user,Registration.Product))return 29;
        foreach(var key in new[]{user,machine}){
            using(var foreign=key.CreateSubKey(Registration.Product))foreign.SetValue("DisplayName","Foreign entry");
            if(!Blocked(r)||r.Uninstall()||Read(key,Registration.Product,"DisplayName")!="Foreign entry")return 30;
            key.DeleteSubKey(Registration.Product);
        }
        r.Install();
        if(!r.ProductOwned()||!File.Exists(r.Helper)||r.SettingsMissing()||r.RecoveryRequired()||
           Read(user,Registration.Product,"UninstallString")!="\""+r.Helper+"\" --uninstall"||
           Read(user,Registration.Product,"SettingsApp")!=r.Source||Read(user,cls,"SettingsApp")!=r.Source)return 31;
        r.SetLanguage("ko");
        const string id="-1234ABCD-0000000000000011-0000000000000022";
        using(var choices=user.CreateSubKey(Registration.Choices)){
            choices.SetValue("H"+id,1);
            choices.SetValue("P"+id,new byte[540]);
            choices.SetValue("other","Keep this");
            choices.SetValue("P-"+id.Substring(1).Replace("11","33"),new byte[]{4,5});
        }
        if(!r.Remove()||r.Language()!="ko"||!r.ProductOwned()||!File.Exists(r.Helper))return 32;
        using(var choices=user.OpenSubKey(Registration.Choices))
            if(choices.ValueCount!=4)return 33;
        r.Install();
        using(var busy=new FileStream(r.Dll,FileMode.Open,FileAccess.Read,FileShare.Read)){
            if(r.Uninstall()||!r.ProductOwned()||!File.Exists(r.Helper)||Has(user,bind)||Has(user,cls)||
               !MenusCorrect(user,false)||r.Language()!="ko")return 34;
        }
        if(!r.Uninstall()||r.Language()!="en"||Has(user,Registration.Product)||File.Exists(r.Dll)||File.Exists(r.Helper))return 35;
        using(var choices=user.OpenSubKey(Registration.Choices))
            if(choices.ValueCount!=2||choices.GetValue("H"+id)!=null||choices.GetValue("P"+id)!=null||
               Read(user,Registration.Choices,"other")!="Keep this")return 36;
        r.Install();
        using(var key=user.OpenSubKey(Registration.Product,true))key.SetValue("UninstallString","changed externally");
        if(r.ProductOwned()||r.Uninstall()||Read(user,Registration.Product,"UninstallString")!="changed externally")return 37;
        using(var key=user.OpenSubKey(Registration.Product,true))key.SetValue("UninstallString","\""+r.Helper+"\" --uninstall");
        File.WriteAllText(r.Helper,"different removal file");
        if(r.State()!=InstallState.Conflict||r.Uninstall()||File.ReadAllText(r.Helper)!="different removal file"||
           !r.ProductOwned())return 38;
        File.Delete(r.Helper);
        if(!r.Uninstall()||Has(user,Registration.Product)||Has(user,bind)||Has(user,cls))return 39;
        var bin=Path.GetDirectoryName(r.Dll);
        Directory.CreateDirectory(bin);
        r.Install();
        if(!r.Uninstall()||!Directory.Exists(bin))return 40;
        Directory.Delete(bin);
        r.Install();
        File.Delete(r.Dll);
        File.Delete(r.Helper);
        if(r.State()!=InstallState.Repair||!r.Uninstall()||Has(user,bind)||Has(user,cls)||!MenusCorrect(user,false)||
           Has(user,Registration.Product)||Directory.Exists(bin)||!Directory.Exists(Path.GetDirectoryName(bin)))return 41;
        return 0;
    }
}
#endif
