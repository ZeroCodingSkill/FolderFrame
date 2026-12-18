using System;
using System.IO;
using System.Reflection;
using System.Linq;
using System.Collections.Generic;
using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

internal enum InstallState { Ready, Registered, Conflict, Repair, Previous, UpdateOn, UpdateOff, ResumeOn, ResumeOff, Newer }
internal sealed partial class Registration {
    readonly string[] identities;
    internal string Id=>identities[0];
    internal string ClassPath=>@"Software\Classes\CLSID\"+Id;
    internal string Server=>ClassPath+@"\InprocServer32";
    internal const string Binding=@"Software\Classes\Directory\shellex\{E357FCCD-A995-4576-B01F-234630154E96}";
    string Owner=>"FolderFrame.Explorer."+Version;
    internal const string LegacyNode=@"Software\Microsoft\Windows\CurrentVersion\Explorer\MyComputer\NameSpace\{9CF57A5E-A811-4763-BB46-05D451C9614A}";
    internal const string LegacyClass=@"Software\Classes\CLSID\{9CF57A5E-A811-4763-BB46-05D451C9614A}";
    const string Preference=@"Software\FolderFrame";
    internal const string ProviderDll="FolderFrameDirectory.dll";
    const string Label="FolderFrame folder previews";
    readonly RegistryKey user,machine;
    readonly string local;
    readonly bool isolated;
    internal readonly string Dll;

    [DllImport("shell32.dll")] static extern void SHChangeNotify(uint e,uint flags,IntPtr a,IntPtr b);

    internal Registration(RegistryKey user,RegistryKey machine,string local,bool isolated,string source=null)
        :this(user,machine,local,isolated,source,null){}
    Registration(RegistryKey user,RegistryKey machine,string local,bool isolated,string source,Release previous){
        this.user=user;this.machine=machine;
        this.local=local;
        this.previous=previous;
        identities=ShellIds(Version);
        this.isolated=isolated;
        Dll=Path.Combine(local,"FolderFrame","Explorer-"+Version,ProviderDll);
        Helper=Path.Combine(Path.GetDirectoryName(Dll),RemovalFile);
        Source=source??Assembly.GetExecutingAssembly().Location;
        definitions=new Lazy<MenuPart[]>(()=>DescribeMenus().ToArray());
    }
    internal static Registration Current(){
        return new Registration(Registry.CurrentUser,Registry.LocalMachine,
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),false);
    }
    // UI language is deliberately separate from COM registration. The native
    // provider never reads this preference. English is the unconditional default.
    internal static bool IsLanguage(string code)=>code=="en"||code=="ko"||code=="ja";
    internal string Language(){
        using(var key=user.OpenSubKey(Preference)){
            string code=key?.GetValue("Language",null,RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
            return IsLanguage(code)?code:"en";
        }
    }
    internal void SetLanguage(string code){
        if(!IsLanguage(code))throw new ArgumentOutOfRangeException(nameof(code));
        using(var key=user.CreateSubKey(Preference))key.SetValue("Language",code,RegistryValueKind.String);
    }
    internal static byte[] Resource(string name){
        using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream(name)){
            var result=new byte[checked((int)s.Length)];
            int offset=0;
            while(offset<result.Length){
                int n=s.Read(result,offset,result.Length-offset);
                if(n==0)throw new EndOfStreamException();
                offset+=n;
            }
            return result;
        }
    }
    static bool Same(string a,string b)=>string.Equals(a,b,StringComparison.OrdinalIgnoreCase);
    static bool Exists(RegistryKey root,string key){
        using(var k=root.OpenSubKey(key))return k!=null;
    }
    static string Value(RegistryKey key,string name){
        return key?.GetValue(name,null,RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
    }
    static bool Only(RegistryKey key,string[] values,params string[] children){
        return key.GetValueNames().All(n=>values.Contains(n,StringComparer.OrdinalIgnoreCase))&&
               key.GetSubKeyNames().All(n=>children.Contains(n,StringComparer.OrdinalIgnoreCase));
    }
    static void ValidateLocal(string path){
        if(string.IsNullOrWhiteSpace(path)||path.Length>=245||path.Length<4||path[1]!=':'||
           path[2]!='\\'||!Same(path,Path.GetFullPath(path))||
           new DriveInfo(Path.GetPathRoot(path)).DriveType!=DriveType.Fixed)
            throw new InstallIOException("Choose a folder on this PC.");
        for(var dir=new DirectoryInfo(path);dir!=null;dir=dir.Parent){
            if(!dir.Exists)continue;
            if((dir.Attributes&(FileAttributes.Offline|FileAttributes.ReparsePoint))!=0)
                throw new InstallIOException("Choose a folder on this PC that’s available offline and isn’t a link to another folder.");
        }
    }
    bool DllMatches()=>MatchesFile(Dll,ProviderDll);
    // Folder items have no file stream. Scope this policy to the private
    // provider CLSID only. Never set it on the shell's thumbnail IID, on
    // another provider or on an image, document or video association.
    internal const string ItemMode="DisableProcessIsolation";
    bool UsesItemMode=>Version!="0.5.1"&&Version!="0.5.2";
    bool ClassFields(RegistryKey key,bool incomplete){
        if(!Only(key,new[]{"","Owner","SettingsApp",ItemMode},"InprocServer32"))return false;
        object mode=key.GetValue(ItemMode,null,RegistryValueOptions.DoNotExpandEnvironmentNames);
        if(!UsesItemMode)return mode==null;
        return mode==null?incomplete:object.Equals(mode,1)&&key.GetValueKind(ItemMode)==RegistryValueKind.DWord;
    }
    bool ClassComplete(){
        using(var c=user.OpenSubKey(ClassPath))return c!=null&&ClassFields(c,false);
    }
    bool OurClass(){
        using(var c=user.OpenSubKey(ClassPath))
        using(var dll=user.OpenSubKey(Server)){
            return Value(c,"Owner")==Owner&&Value(c,"")==Label&&ExePath(Value(c,"SettingsApp"))&&
                ClassFields(c,true)&&
                Same(Value(dll,""),Dll)&&Value(dll,"ThreadingModel")=="Apartment"&&Only(dll,new[]{"","ThreadingModel"});
        }
    }
    bool OurBinding(){
        using(var key=user.OpenSubKey(Binding))return Same(Value(key,""),Id)&&Value(key,"FolderFrameOwner")==Owner&&
            Only(key,new[]{"","FolderFrameOwner"});
    }
    bool MachineConflict()=>Exists(machine,Binding)||Exists(machine,ClassPath);
    internal bool CanRefresh(bool enabled){
        return State()==(enabled?InstallState.Registered:InstallState.Ready)&&DllMatches();
    }
    internal bool Removable()=>HasRemovable(null);
    bool HasRemovable(bool? menu)=>OwnAutoReceipt()||OurClass()||OurBinding()||
        (menu??AnyMenu())||(!Exists(user,ClassPath)&&DllMatches());
    bool HasPrevious(){
        if(Exists(user,LegacyNode)||Exists(user,LegacyClass))return true;
        using(var prior=user.OpenSubKey(@"Software\Classes\CLSID\{6AFF22B7-63D2-408D-9718-A89D3E5787F8}")){
            string owner=Value(prior,"Owner");
            return owner=="FolderFrame.Explorer.0.4"||owner=="FolderFrame.Explorer.0.5";
        }
    }
    internal InstallState State()=>InspectState(out _);
    // Use the same live menu scan for the controls on a single render.
    // Install, update and removal revalidate ownership under their locks.
    internal InstallState SettingsState(out bool canRemove){
        var state=InspectState(out bool? menu);
        canRemove=state==InstallState.Registered||HasRemovable(menu);
        return state;
    }
    InstallState InspectState(out bool? menu){
        menu=null;
        if(previous==null){
#if !FF_REMOVAL
            var update=UpdateState();
            if(update.HasValue)return update.Value;
#else
            if(HasUpdateRecord())return InstallState.Conflict;
#endif
        }
        return InspectLocal(out menu);
    }
    InstallState LocalState()=>InspectLocal(out _);
    InstallState InspectLocal(out bool? menu){
        menu=null;
        if(HasPrevious())return InstallState.Previous;
        if(ProductConflict()||MachineConflict()||!InspectMenus(out bool any,out bool complete))return InstallState.Conflict;
        menu=any;
        var bind=Exists(user,Binding);
        var cls=Exists(user,ClassPath);
        if((bind&&!OurBinding())||(cls&&!OurClass()))return InstallState.Conflict;
        if(!bind&&!cls&&!any)return File.Exists(Dll)&&!DllMatches()?InstallState.Conflict:InstallState.Ready;
        return bind&&cls&&ClassComplete()&&DllMatches()&&ProductOwned()&&MatchesFile(Helper,RemovalFile)&&
            !SettingsMissing()&&complete?InstallState.Registered:InstallState.Repair;
    }
    void Notify(){
        // Wait for the association notification on this setup worker before
        // a new process asks the shell to render visible folder thumbnails.
        const uint AssociationChanged=0x08000000,Flush=0x1000;
        if(!isolated)SHChangeNotify(AssociationChanged,Flush,IntPtr.Zero,IntPtr.Zero);
    }
    // Install the association last. If any earlier step fails, no shell
    // client can route a request to a partially installed provider.
    internal void Install(Action beforeBinding=null,bool restoreOnMissing=false){
#if !FF_REMOVAL
        if(Compatibility.WrongArchitecture)throw new InstallStateException(Compatibility.ArchitectureWarning);
#endif
        if(previous!=null)throw new InvalidOperationException();
        using(var guard=new ChangeGuard(Bin))InstallCore(beforeBinding,restoreOnMissing);
    }
    void InstallCore(Action beforeBinding,bool restoreOnMissing){
        var state=State();
        if(state==InstallState.Registered)return;
        if(state!=InstallState.Ready)throw new InstallStateException("Check the current FolderFrame installation before trying again.");
        var bin=Path.GetDirectoryName(Dll);
        ValidateLocal(bin);
        int folders=(Directory.Exists(bin)?0:1)|(Directory.Exists(Path.GetDirectoryName(bin))?0:2);
        var data=Resource(ProviderDll);
        bool madeFile=false,madeClass=false,madeBinding=false;
        bool madeProduct=false,madeHelper=false;
        var parents=new string('0',Parents.Length).ToCharArray();
        string previousSource=null;
        var madeMenus=new List<MenuPart>();
        try{
            Directory.CreateDirectory(bin);
            ValidateLocal(bin);
            if(!File.Exists(Dll)){
                using(var dst=new FileStream(Dll,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    madeFile=true;
                    dst.Write(data,0,data.Length);
                }
            }
            if(!DllMatches())throw new InstallIOException("An installed file doesn’t match this version of FolderFrame. Extract the app again.");
            CreateParents(parents);
            PrepareProduct(ref madeProduct,ref madeHelper,new string(parents),folders,ref previousSource);
            if(MachineConflict()||Exists(user,ClassPath)||Exists(user,Binding))throw new InstallStateException("The File Explorer settings changed. Reopen FolderFrame and try again.");
            using(var c=user.CreateSubKey(ClassPath)){
                if(c.ValueCount!=0||c.SubKeyCount!=0)throw new InstallStateException("Another File Explorer extension is using the same identifier.");
                madeClass=true;
                c.SetValue("Owner",Owner);
                c.SetValue("",Label);
                c.SetValue("SettingsApp",Source);
                c.SetValue(ItemMode,1,RegistryValueKind.DWord);
                using(var s=c.CreateSubKey("InprocServer32")){
                    s.SetValue("",Dll);
                    s.SetValue("ThreadingModel","Apartment");
                }
            }
            foreach(var menu in Menus())menu.Register(user,machine,madeMenus);
            beforeBinding?.Invoke();
            if(MachineConflict()||Exists(user,Binding))throw new InstallStateException("Another extension is already providing folder previews.");
            using(var k=user.CreateSubKey(Binding)){
                if(k.ValueCount!=0||k.SubKeyCount!=0)throw new InstallStateException("Another extension is already providing folder previews.");
                madeBinding=true;
                k.SetValue("FolderFrameOwner",Owner);
                k.SetValue("",Id);
            }
            if(State()!=InstallState.Registered)throw new InstallIOException("FolderFrame couldn’t verify that the extension was installed. Reopen the app and check compatibility.");
            SaveMissingReset(restoreOnMissing);
        }catch{
            if(madeBinding)DropBinding(true);
            bool changed=false;
            DropMenus(madeMenus,true,ref changed);
            if(madeClass)DropClass(true);
            PruneParents(new string(parents));
            if(!madeProduct)RollBackProduct(previousSource,new string(parents));
            if(madeFile&&!Exists(user,ClassPath)&&!MenuReference())DeletePayload();
            if(madeProduct)DropProduct(true);
            if(madeHelper&&!Exists(user,Product))RemoveComponent(RemovalFile);
            EmptyBin(folders);
            throw;
        }
        Notify();
    }
    void DropBinding(bool partial){
        using(var key=user.OpenSubKey(Binding,true)){
            if(key==null)return;
            if(!Only(key,new[]{"","FolderFrameOwner"})||Value(key,"FolderFrameOwner")!=Owner)return;
            if(!Same(Value(key,""),Id)&&!(partial&&key.GetValue("")==null))return;
        }
        user.DeleteSubKey(Binding,false);
    }
    void DropClass(bool partial){
        if(!partial&&!OurClass())return;
        using(var c=user.OpenSubKey(ClassPath)){
            if(Value(c,"Owner")!=Owner||!ClassFields(c,true))return;
        }
        using(var server=user.OpenSubKey(Server)){
            if(server!=null&&(!Only(server,new[]{"","ThreadingModel"})||
                (!Same(Value(server,""),Dll)&&!(partial&&server.GetValue("")==null))))return;
        }
        user.DeleteSubKey(Server,false);
        user.DeleteSubKey(ClassPath,false);
    }
    bool DeletePayload()=>RemoveComponent(ProviderDll);
    internal bool Remove(Action beforeDelete=null){
        using(var guard=new ChangeGuard(Bin)){
            if(previous!=null||HasUpdateRecord())return false;
            return RemoveCore(beforeDelete);
        }
    }
    bool RemoveCore(Action beforeDelete){
        bool changed=false;
        try{
            bool autoRemoved=StopAutomatic();
            if(OurBinding()){DropBinding(false);changed=true;}
            DropMenus(Menus(),false,ref changed);
            // A different program may have installed its own association. We
            // leave that key intact. Never break a modified reference to us.
            using(var key=user.OpenSubKey(Binding))if(Same(Value(key,""),Id))return false;
            if(OurClass()){DropClass(false);changed=true;}
            if(Exists(user,ClassPath)||MenuReference())return false;
            ReleaseParents();
            if(changed&&beforeDelete!=null&&CanRefresh(false))beforeDelete();
            return DeletePayload()&&autoRemoved;
        }finally{if(changed)Notify();}
    }
}
