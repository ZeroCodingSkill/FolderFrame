using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

// One account, one fixed installation directory. Downloaded setup files and
// user folders are never removal targets. The second EXE can finish removal
// even when the settings window that enabled the extension is gone.
internal sealed partial class Registration {
    sealed class Release {
        internal readonly string Number,ProviderHash,HelperHash;
        internal Release(string number,string provider,string helper){
            Number=number;ProviderHash=provider;HelperHash=helper;
        }
    }
    readonly Release previous;
    string Version=>previous?.Number??BuildVersion;
    const string UpdateRecord="PendingUpgradeV1";
    bool HasUpdateRecord(){
        using(var pref=user.OpenSubKey(Preference))
            return pref?.GetValue(UpdateRecord,null,RegistryValueOptions.DoNotExpandEnvironmentNames)!=null;
    }
    internal const string RemovalFile="FolderFrame-Uninstall.exe";
    internal const string Product=@"Software\Microsoft\Windows\CurrentVersion\Uninstall\FolderFrame";
    internal const string Choices=Preference+@"\Folders\v1";
    internal readonly string Helper,Source;
    string Bin=>Path.GetDirectoryName(Dll);
    string RemovalCommand=>"\""+Helper+"\" --uninstall";
    static string Hex(byte[] bytes)=>BitConverter.ToString(bytes).Replace("-","");
    static string Hash(byte[] bytes){
        using(var h=SHA256.Create())return Hex(h.ComputeHash(bytes));
    }
    static string Hash(Stream file){
        using(var h=SHA256.Create())return Hex(h.ComputeHash(file));
    }
    static bool HashForm(string s)=>s!=null&&Regex.IsMatch(s,@"\A[0-9A-F]{64}\z");
    sealed class ChangeGuard:IDisposable {
        readonly Mutex mutex;
        internal ChangeGuard(string bin){
            mutex=new Mutex(false,@"Local\FolderFrame.Change."+Hash(Encoding.Unicode.GetBytes(bin.ToUpperInvariant())));
            try{
                if(mutex.WaitOne(10000))return;
            }catch(AbandonedMutexException){return;}
            mutex.Dispose();
            throw new InstallIOException("FolderFrame is still making changes. Wait for it to finish, then try again.");
        }
        public void Dispose(){mutex.ReleaseMutex();mutex.Dispose();}
    }
    static bool Present(string path){
        try{File.GetAttributes(path);return true;}
        catch(FileNotFoundException){return false;}
        catch(DirectoryNotFoundException){return false;}
    }
    static bool ExePath(string path){
        if(string.IsNullOrEmpty(path)||path.Length>=260||path.Length<7||path[1]!=':'||
           path[2]!='\\'||!path.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)||
           path.Substring(3).IndexOfAny(new[]{':','"','*','?','<','>','|','/'})>=0)return false;
        try{
            return Same(path,Path.GetFullPath(path));
        }catch(Exception){return false;}
    }
    static bool IsLocalExe(string path)=>ExePath(path)&&new DriveInfo(path.Substring(0,3)).DriveType==DriveType.Fixed;
    static bool LocalFile(string path){
        if(!Present(path))return false;
        ValidateLocal(Path.GetDirectoryName(path));
        return (File.GetAttributes(path)&(FileAttributes.Directory|FileAttributes.Offline|FileAttributes.ReparsePoint))==0;
    }

#if !FF_REMOVAL
    // The resources in this loaded assembly never change. Disk files are
    // still opened and hashed at every ownership and removal check.
    static Lazy<string> DigestOfResource(string name)=>new Lazy<string>(()=>{
        using(var data=Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            return Hash(data);
    });
    static readonly Lazy<string> providerDigest=DigestOfResource(ProviderDll);
    static readonly Lazy<string> helperDigest=DigestOfResource(RemovalFile);
    static readonly Lazy<string> automaticDigest=DigestOfResource(AutoFile);
#endif
    string ExpectedHash(string name){
        if(name==AutoFile)return AutoHash();
#if FF_REMOVAL
        using(var key=user.OpenSubKey(Product))
            return Value(key,name==ProviderDll?"ProviderSHA256":"RemovalSHA256");
#else
        if(previous!=null)return name==ProviderDll?previous.ProviderHash:previous.HelperHash;
        if(name==ProviderDll)return providerDigest.Value;
        if(name==RemovalFile)return helperDigest.Value;
        throw new ArgumentException("Unknown component.");
#endif
    }
    bool MatchesFile(string path,string name){
        if(!LocalFile(path))return false;
        string expected=ExpectedHash(name);
        if(!HashForm(expected))return false;
        using(var input=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read|FileShare.Delete)){
            return input.Length<=16*1024*1024&&Hash(input)==expected;
        }
    }

    // Verify and remove the same open object. A running image can deny a
    // deletion even with POSIX semantics. Keep a locked file retryable and
    // never schedule a path for deletion after its owner could have changed.
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern SafeFileHandle CreateFile(string path,uint access,uint share,IntPtr sa,uint creation,uint flags,IntPtr template);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool SetFileInformationByHandle(SafeFileHandle h,int kind,ref uint data,uint bytes);
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool SetFileInformationByHandle(SafeFileHandle h,int kind,byte[] data,uint bytes);
    [StructLayout(LayoutKind.Sequential)] struct Tags {internal uint Attributes,Tag;}
    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool GetFileInformationByHandleEx(SafeFileHandle h,int kind,out Tags tags,uint bytes);
    bool RetireMapped(SafeFileHandle h){
        // Only a verified, non-readonly component can reach this point.
        // An inert temporary file lets Explorer finish using the old image
        // without a forced restart, scheduled task or cleanup script.
        var local=Path.GetDirectoryName(Path.GetDirectoryName(Bin));
        string temp=Path.Combine(local,"Temp");
        ValidateLocal(temp);
        if(isolated)Directory.CreateDirectory(temp);
        if(!Directory.Exists(temp))return false;
        var path=Path.Combine(temp,"FolderFrame-uninstalled-"+Guid.NewGuid().ToString("N")+".tmp");
        return RenameUnsharedFile(h,path);
    }
    static bool RenameUnsharedFile(SafeFileHandle h,string path){
        if(path.Length>=260||IntPtr.Size!=8)return false;
        var name=Encoding.Unicode.GetBytes(path);
        var record=new byte[24+name.Length]; // x64 FILE_RENAME_INFO, no replace, no root handle
        BitConverter.GetBytes(name.Length).CopyTo(record,16);
        name.CopyTo(record,20);
        return SetFileInformationByHandle(h,3,record,(uint)record.Length);
    }
    bool RemoveComponent(string name){
        if(name!=ProviderDll&&name!=RemovalFile&&name!=AutoFile)throw new ArgumentException("Unknown component.");
        var file=Path.Combine(Bin,name);
        try{
            if(!Present(file))return true;
            if(!LocalFile(file))return false;
            var expected=ExpectedHash(name);
            if(!HashForm(expected))return false;
            const uint ReadDelete=0x80010000,OpenReparse=0x00200000;
            using(var h=CreateFile(file,ReadDelete,1,IntPtr.Zero,3,OpenReparse,IntPtr.Zero)){
                if(h.IsInvalid)return false;
                Tags t;
                if(!GetFileInformationByHandleEx(h,9,out t,8)||
                   (t.Attributes&(uint)(FileAttributes.Directory|FileAttributes.Offline|FileAttributes.ReparsePoint|FileAttributes.ReadOnly))!=0)return false;
                using(var stream=new FileStream(h,FileAccess.Read)){
                    if(stream.Length>16*1024*1024||Hash(stream)!=expected)return false;
                    uint flags=3; // FILE_DISPOSITION_DELETE | FILE_DISPOSITION_POSIX_SEMANTICS
                    if(!SetFileInformationByHandle(h,21,ref flags,4)){
                        flags=1;
                        if(!SetFileInformationByHandle(h,4,ref flags,4)&&
                           (Marshal.GetLastWin32Error()!=5||!RetireMapped(h)))return false;
                    }
                }
            }
            return !Present(file);
        }catch(IOException){return false;}catch(UnauthorizedAccessException){return false;}
    }
    void EmptyBin(int created){
        try{
            ValidateLocal(Bin);
            if((created&1)!=0&&Directory.Exists(Bin)&&!Directory.EnumerateFileSystemEntries(Bin).Any())Directory.Delete(Bin);
            var parent=Path.GetDirectoryName(Bin);
            if((created&2)!=0&&Directory.Exists(parent)&&!Directory.EnumerateFileSystemEntries(parent).Any())Directory.Delete(parent);
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }

    // Keep the created/existing bits for these exact shared shell parents.
    // Only prune empty keys this installation actually created. No registry
    // string is ever accepted as a deletion path.
    static readonly string[] AllParents=new[]{
        @"Software\Classes\CLSID",@"Software\Classes\Directory",
        @"Software\Classes\Directory\shell",@"Software\Classes\Directory\shellex",
        @"Software\Classes\SystemFileAssociations"
    }.Concat(MediaExtensions.SelectMany(ext=>new[]{FileMenu+ext,FileMenu+ext+@"\shell"})).ToArray();
    static readonly string[] EarlyParents=AllParents.Take(5+2*LegacyCount).ToArray();
    string[] Parents=>LegacyMedia?EarlyParents:AllParents;
    bool ValidParents(string mask)=>mask!=null&&mask.Length==Parents.Length&&mask.All(c=>c=='0'||c=='1');
    [DllImport("advapi32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int RegCreateKeyExW(SafeRegistryHandle parent,string name,int reserved,string cls,int options,
        int access,IntPtr security,out SafeRegistryHandle child,out int disposition);
    void CreateParents(char[] created,int start=0){
        for(int i=start;i<Parents.Length;++i){
            if(Exists(user,Parents[i]))continue;
            SafeRegistryHandle h;
            int disposition;
            int error=RegCreateKeyExW(user.Handle,Parents[i],0,null,0,0x20019,IntPtr.Zero,out h,out disposition);
            h?.Dispose();
            if(error!=0)throw new InstallIOException("FolderFrame couldn’t set up the right-click commands in File Explorer.");
            if(disposition==1)created[i]='1';
        }
    }
    void PruneParents(string mask){
        if(!ValidParents(mask))return;
        for(int i=Parents.Length-1;i>=0;--i)if(mask[i]=='1')DropEmpty(Parents[i]);
    }
    void ReleaseParents(){
        if(!ProductOwned())return;
        using(var k=user.OpenSubKey(Product,true)){
            string mask=Value(k,"CreatedParents");
            if(!ValidParents(mask)||!mask.Contains("1"))return;
            PruneParents(mask);
            if(Value(k,"CreatedParents")==mask)k.SetValue("CreatedParents",new string('0',Parents.Length));
        }
    }
    static readonly string[] ProductFields={"FolderFrameOwner","DisplayName","DisplayVersion","Publisher",
        "DisplayIcon","InstallLocation","UninstallString","NoModify","NoRepair","SettingsApp",
        "ProviderSHA256","RemovalSHA256","CreatedParents","CreatedDirectories"};
    internal bool ProductOwned(){
        using(var k=user.OpenSubKey(Product)){
            if(Value(k,"FolderFrameOwner")!=Owner||!Only(k,ProductFields)||k.ValueCount!=ProductFields.Length||
               Value(k,"DisplayName")!="FolderFrame"||Value(k,"DisplayVersion")!=Version||
               Value(k,"Publisher")!="FolderFrame"||!Same(Value(k,"InstallLocation"),Bin)||
               !Same(Value(k,"DisplayIcon"),"\""+Helper+"\",0")||!Same(Value(k,"UninstallString"),RemovalCommand)||
               !object.Equals(k.GetValue("NoModify"),1)||!object.Equals(k.GetValue("NoRepair"),1)||
               !(k.GetValue("CreatedDirectories") is int dirs)||dirs<0||dirs>3||
               !ExePath(Value(k,"SettingsApp"))||!ValidParents(Value(k,"CreatedParents"))||!HashForm(Value(k,"ProviderSHA256"))||
               !HashForm(Value(k,"RemovalSHA256")))return false;
#if !FF_REMOVAL
            if(Value(k,"ProviderSHA256")!=ExpectedHash(ProviderDll)||Value(k,"RemovalSHA256")!=ExpectedHash(RemovalFile))return false;
#endif
            return ProductFields.All(n=>k.GetValueKind(n)==
              (n=="NoModify"||n=="NoRepair"||n=="CreatedDirectories"?RegistryValueKind.DWord:RegistryValueKind.String));
        }
    }
    internal bool ProductConflict(){
        if(Exists(machine,Product))return true;
        if(Exists(user,Product)&&!ProductOwned())return true;
        if(Present(Helper)&&!MatchesFile(Helper,RemovalFile))return true;
        return false;
    }
    bool StandaloneHelper()=>!Exists(user,Product)&&MatchesFile(Helper,RemovalFile);
    internal bool HasUninstallFiles()=>ProductOwned()||StandaloneHelper();
    internal bool CanUninstall()=>ProductOwned()||Removable()||StandaloneHelper();
    internal bool SettingsMissing(){
        if(!ProductOwned())return false;
        using(var k=user.OpenSubKey(Product)){
            var path=Value(k,"SettingsApp");
            if(!IsLocalExe(path)||!Directory.Exists(Path.GetPathRoot(path)))return false;
            ValidateLocal(Path.GetDirectoryName(path));
            return !Present(path);
        }
    }
    internal bool RecoveryRequired(){
        if(!SettingsMissing()||!OurClass()||!OurBinding())return false;
        using(var k=user.OpenSubKey(Product))
        using(var c=user.OpenSubKey(ClassPath))return Same(Value(k,"SettingsApp"),Value(c,"SettingsApp"));
    }
    void PrepareProduct(ref bool created,ref bool fileMade,string parents,int dirs,ref string previousSource){
        if(!IsLocalExe(Source)||!LocalFile(Source)||Same(Source,Helper))
            throw new InstallIOException("Before you turn on FolderFrame, extract all its files to a folder you plan to keep on this PC.");
        if(ProductConflict())throw new InstallIOException("Another app is using the FolderFrame entry in Installed apps.");
        if(!Present(Helper)){
            var bytes=Resource(RemovalFile);
            using(var output=new FileStream(Helper,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                fileMade=true;
                output.Write(bytes,0,bytes.Length);
            }
        }
        if(!MatchesFile(Helper,RemovalFile))throw new InstallIOException("The uninstaller doesn’t match this version of FolderFrame.");
        bool existing=ProductOwned();
        using(var k=user.CreateSubKey(Product)){
            if(!existing){
                if(k.ValueCount!=0||k.SubKeyCount!=0)throw new InstallIOException("The entry in Installed apps changed. Reopen FolderFrame and try again.");
                created=true;
                k.SetValue("FolderFrameOwner",Owner);
                k.SetValue("DisplayName","FolderFrame");
                k.SetValue("DisplayVersion",Version);
                k.SetValue("Publisher","FolderFrame");
                k.SetValue("DisplayIcon","\""+Helper+"\",0");
                k.SetValue("InstallLocation",Bin);
                k.SetValue("UninstallString",RemovalCommand);
                k.SetValue("NoModify",1);
                k.SetValue("NoRepair",1);
                k.SetValue("CreatedDirectories",dirs);
            }
            if(existing)previousSource=Value(k,"SettingsApp");
            k.SetValue("CreatedParents",parents);
            k.SetValue("SettingsApp",Source);
            k.SetValue("ProviderSHA256",ExpectedHash(ProviderDll));
            k.SetValue("RemovalSHA256",ExpectedHash(RemovalFile));
        }
        if(!ProductOwned())throw new InstallIOException("FolderFrame couldn’t verify its entry in Installed apps.");
    }
    void RollBackProduct(string previous,string parents){
        if(previous==null||!ProductOwned())return;
        using(var k=user.OpenSubKey(Product,true)){
            if(Value(k,"CreatedParents")==parents)k.SetValue("CreatedParents",new string('0',Parents.Length));
            if(Same(Value(k,"SettingsApp"),Source))k.SetValue("SettingsApp",previous);
        }
    }
    bool DropProduct(bool partial){
        if(!Exists(user,Product))return true;
        if(!ProductOwned()){
            if(!partial)return false;
            using(var k=user.OpenSubKey(Product)){
                if(Value(k,"FolderFrameOwner")!=Owner||!Only(k,ProductFields))return false;
            }
        }
        user.DeleteSubKey(Product,false);
        return !Exists(user,Product);
    }
    void DropEmpty(string path){
        using(var k=user.OpenSubKey(path))if(k==null||k.SubKeyCount!=0||k.ValueCount!=0)return;
        user.DeleteSubKey(path,false);
    }
    // Consent for automatic removal is independent of the one-time rebuild
    // on activation. Nothing records the folders that were viewed.
    const string MissingReset="RefreshOnMissingV1";
    static bool? ReadMissingReset(RegistryKey key){
        if(key?.GetValue(MissingReset) is int n&&(n==0||n==1)&&
           key.GetValueKind(MissingReset)==RegistryValueKind.DWord)return n==1;
        return null;
    }
    internal bool? MissingResetChoice(){
        using(var pref=user.OpenSubKey(Preference))return ReadMissingReset(pref);
    }
    void SaveMissingReset(bool allow){
        using(var pref=user.CreateSubKey(Preference)){
            if(pref.GetValue(MissingReset)!=null&&!ReadMissingReset(pref).HasValue)
                throw new InstallIOException("The automatic removal setting changed. Review your FolderFrame settings and try again.");
            pref.SetValue(MissingReset,allow?1:0,RegistryValueKind.DWord);
        }
    }
    void ForgetPreferences(){
        using(var k=user.OpenSubKey(Choices,true)){
            if(k!=null)foreach(var n in k.GetValueNames()){
                if(!Regex.IsMatch(n,@"\A[HP]-[0-9A-F]{8}-[0-9A-F]{16}-[0-9A-F]{16}\z"))continue;
                if(n[0]=='H'&&k.GetValueKind(n)==RegistryValueKind.DWord&&object.Equals(k.GetValue(n),1))
                    k.DeleteValue(n,false);
                if(n[0]=='P'&&k.GetValueKind(n)==RegistryValueKind.Binary&&(k.GetValue(n) as byte[])?.Length==540)
                    k.DeleteValue(n,false);
            }
        }
        using(var pref=user.OpenSubKey(Preference,true)){
            if(ReadMissingReset(pref).HasValue)pref.DeleteValue(MissingReset,false);
            string lang=Value(pref,"Language");
            if(IsLanguage(lang)&&pref.GetValueKind("Language")==RegistryValueKind.String)
                pref.DeleteValue("Language",false);
        }
        DropEmpty(Choices);
        DropEmpty(Preference+@"\Folders");
        DropEmpty(Preference);
    }
    // Disable keeps choices, full removal clears only known FolderFrame data.
    // Leave the retry entry until all owned files have actually gone.
    internal ResetResult RemovalReset {get;private set;}
    internal bool Uninstall(Action beforeDelete=null,bool missingOnly=false,bool restoreSaved=false){
        using(var guard=new ChangeGuard(Bin)){
            RemovalReset=ResetResult.Skipped;
            if(previous!=null||HasUpdateRecord())return false;
            if(missingOnly&&!RecoveryRequired())return false;
            if(!CanUninstall()||HasPrevious())return false;
            if(missingOnly)restoreSaved=MissingResetChoice()==true;
            bool removed=RemoveCore(beforeDelete);
            if(OurBinding()||OurClass()||AnyMenu())return false;
            if(!removed)return false;
            if(Exists(user,Product)&&!ProductOwned())return false;
            if(Present(Helper)&&!MatchesFile(Helper,RemovalFile))return false;
            int dirs=0;
            using(var product=user.OpenSubKey(Product))if(product?.GetValue("CreatedDirectories") is int d)dirs=d;
            ForgetPreferences();
            if(!RemoveComponent(RemovalFile))return false;
            if(!DropProduct(false))return false;
            EmptyBin(dirs);
            // Keep the change lock through the final cache request. Cleanup
            // failure is reported separately from the completed uninstall.
            if(restoreSaved)RemovalReset=RestoreRemovedPreviews();
            return true;
        }
    }
}
