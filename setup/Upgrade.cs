using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Win32;

// Releases.json pins each supported pair of shipped components. Never
// accept a registry-supplied path or digest as a release.
internal sealed partial class Registration {
    internal static string LatestPrior=>Compatible.FirstOrDefault()?.Number;
    static Release KnownRelease(string number)=>Compatible.FirstOrDefault(r=>r.Number==number);
    Registration Prior(Release release,string path)=>new Registration(user,machine,local,isolated,path,release);

    // All writes are exact compare-and-replace operations on known values.
    // Preserve existing registry keys, permissions and saved folder choices.
    sealed class Transition:IDisposable {
        readonly RegistryKey key;
        readonly Dictionary<string,object> before,after;
        internal Transition(RegistryKey user,string path,Dictionary<string,object> from,
                            Dictionary<string,object> to){
            before=from;after=to;
            if(after.Count!=before.Count||before.Keys.Any(n=>!after.ContainsKey(n)))
                throw new InstallStateException("This installation uses a format that FolderFrame doesn’t recognize.");
            key=user.OpenSubKey(path,true);
            if(key==null)throw new InstallIOException("The previous installation changed. Reopen FolderFrame and try again.");
        }
        internal bool Valid(bool resume,bool target=false){
            if(key.ValueCount!=before.Count||!Only(key,after.Keys.ToArray()))return false;
            foreach(var f in before){
                if(!after.ContainsKey(f.Key))return false;
                if(key.GetValueKind(f.Key)!=(f.Value is int?RegistryValueKind.DWord:RegistryValueKind.String))
                    return false;
                object value=key.GetValue(f.Key,null,RegistryValueOptions.DoNotExpandEnvironmentNames);
                bool matchesBefore=object.Equals(value,f.Value);
                bool matchesAfter=object.Equals(value,after[f.Key]);
                if(target && !matchesAfter)return false;
                if(!target && !matchesBefore && !(resume&&matchesAfter))return false;
            }
            return true;
        }
        internal void Write(bool forward,Action<int> checkpoint=null){
            foreach(var name in before.Keys){
                var a=forward?before[name]:after[name];
                var b=forward?after[name]:before[name];
                if(object.Equals(a,b))continue;
                object live=key.GetValue(name,null,RegistryValueOptions.DoNotExpandEnvironmentNames);
                if(key.GetValueKind(name)!=(a is int?RegistryValueKind.DWord:RegistryValueKind.String))
                    throw new InstallIOException("A Windows setting changed during the update. Reopen FolderFrame and try again.");
                if(object.Equals(live,b))continue;
                if(!object.Equals(live,a))throw new InstallIOException("A Windows setting changed during the update. Reopen FolderFrame and try again.");
                key.SetValue(name,b);
            }
        }
        public void Dispose(){key.Dispose();}
    }
    sealed class UpgradePlan {
        internal readonly Registration Old,Next;
        internal readonly string ParentsMask;
        internal readonly int OldDirs,NewDirs;
        internal readonly bool On,Resume;
        readonly List<MenuPart> added=new List<MenuPart>(),created=new List<MenuPart>();
        readonly char[] newParents;
        internal UpgradePlan(Registration old,Registration next,bool on,string parents,int oldDirs,int newDirs,bool resume){
            Old=old;Next=next;On=on;ParentsMask=parents;OldDirs=oldDirs;NewDirs=newDirs;Resume=resume;
            newParents=new string('0',Next.Parents.Length).ToCharArray();
        }
        internal string[] Receipt=>new[]{Old.Version,Next.Version,Old.Source,Next.Source,On?"1":"0",
            OldDirs.ToString(),NewDirs.ToString(),ParentsMask};
        internal InstallState State=>Resume?(On?InstallState.ResumeOn:InstallState.ResumeOff):
                                             (On?InstallState.UpdateOn:InstallState.UpdateOff);
        Dictionary<string,object> ProductValues(Registration app,int dirs)=>new Dictionary<string,object>{
            {"FolderFrameOwner",app.Owner},{"DisplayName","FolderFrame"},{"Publisher","FolderFrame"},
            {"InstallLocation",app.Bin},{"DisplayIcon","\""+app.Helper+"\",0"},
            {"UninstallString",app.RemovalCommand},{"NoModify",1},{"NoRepair",1},
            {"CreatedDirectories",dirs},{"CreatedParents",ParentsMask.Substring(0,app.Parents.Length)},{"SettingsApp",app.Source},
            {"ProviderSHA256",app.ExpectedHash(ProviderDll)},{"RemovalSHA256",app.ExpectedHash(RemovalFile)},
            {"DisplayVersion",app.Version}
        };
        static Dictionary<string,object> BindingValues(Registration app)=>new Dictionary<string,object>{
            {"",app.Id},{"FolderFrameOwner",app.Owner}
        };
        internal void Open(List<Transition> steps){
            RegistryKey user=Next.user;
            if(Next.MachineConflict()||Exists(Next.machine,Product)||
               Next.Menus().Any(p=>Exists(Next.machine,p.Path))||Next.HasPrevious())
                throw new InstallIOException("Another File Explorer extension is using the same settings.");
            steps.Add(new Transition(user,Product,ProductValues(Old,OldDirs),ProductValues(Next,NewDirs)));
            if(!On){
                if(Exists(user,Next.ClassPath)||Exists(user,Binding)||Next.Menus().Any(p=>Exists(user,p.Path))||
                   Old.ShellParts().Any(p=>Exists(user,p.Path)))
                    throw new InstallIOException("Folder preview settings have changed since you opened FolderFrame. Reopen the app and try again.");
                return;
            }
            // Leave all old class factories functional up to the switch.
            // A path which is new to this release must not already be owned
            // by another program, even in a partially resumed update.
            var oldParts=Old.ShellParts().ToDictionary(p=>p.Path,StringComparer.OrdinalIgnoreCase);
            if(oldParts.Values.Any(p=>p.Class&&!p.Owned(user)))
                throw new InstallIOException("A File Explorer extension has changed. Reopen FolderFrame and try again.");
            foreach(var part in Next.ShellParts()){
                MenuPart prior;
                if(!oldParts.TryGetValue(part.Path,out prior)){
                    if((!part.Class&&!part.Path.StartsWith(FileMenu,StringComparison.OrdinalIgnoreCase))||
                       (Exists(user,part.Path)&&(!Resume||!part.Owned(user,true))))
                        throw new InstallIOException("Another extension is already using the settings required by this update.");
                    added.Add(part);
                    continue;
                }
                if(part.Class||prior.Class)throw new InstallIOException("The update uses the same extension identifier as an earlier version. Check that you have the correct download.");
                steps.Add(new Transition(user,part.Path,prior.Fields,part.Fields));
            }
            if(added.Count(p=>p.Class)!=5)throw new InstallIOException("This update is missing a File Explorer component. Download FolderFrame again.");
            // Folder associations switch only after the complete new server
            // and every shell verb have been published.
            steps.Add(new Transition(user,Binding,BindingValues(Old),BindingValues(Next)));
        }
        internal void StageShellParts(Action<int> checkpoint){
            if(!On||added.Count==0)return;
            // Journal the extended parent mask before making any keys. A
            // normal rollback uses actual RegCreateKeyEx dispositions only.
            int begin=Old.Parents.Length;
            Next.CreateParents(newParents,begin);
            for(int i=begin;i<newParents.Length;++i){
                if(newParents[i]!=ParentsMask[i]&&!(Resume&&ParentsMask[i]=='1'))
                    throw new InstallIOException("File associations changed during the update. Reopen FolderFrame and try again.");
            }
            checkpoint?.Invoke(45);
            int n=0;
            foreach(var menu in added){
                if(Exists(Next.machine,menu.Path))throw new InstallIOException("This command is already set up for all users of this PC.");
                if(Resume&&Exists(Next.user,menu.Path)){
                    menu.Complete(Next.user);
                }else menu.Register(Next.user,Next.machine,created,n==0?checkpoint:null);
                if(++n==added.Count/2)checkpoint?.Invoke(47);
            }
            checkpoint?.Invoke(48);
        }
        internal bool UndoShellParts(){
            if(!On||added.Count==0)return true;
            var menus=Resume?added:created;
            bool clean=true;
            foreach(var menu in menus.AsEnumerable().Reverse())
                if(Exists(Next.user,menu.Path)&&!menu.Drop(Next.user,true))clean=false;
            int begin=Old.Parents.Length;
            string mask=Resume?new string('0',begin)+ParentsMask.Substring(begin):new string(newParents);
            Next.PruneParents(mask);
            return clean;
        }
    }

    static bool IsUpdate(InstallState s)=>s==InstallState.UpdateOn||s==InstallState.UpdateOff||
                                           s==InstallState.ResumeOn||s==InstallState.ResumeOff;
    internal string UpdateFrom(){
        using(var key=user.OpenSubKey(Product)){
            var prior=Receipt();
            return prior==null?KnownRelease(Value(key,"DisplayVersion"))?.Number:prior[0];
        }
    }
    string[] Receipt(){
        using(var k=user.OpenSubKey(Preference)){
            var raw=k?.GetValue(UpdateRecord,null,RegistryValueOptions.DoNotExpandEnvironmentNames) as string[];
            if(raw==null||raw.Length!=8||k.GetValueKind(UpdateRecord)!=RegistryValueKind.MultiString||
               KnownRelease(raw[0])==null||raw[1]!=BuildVersion||!ExePath(raw[2])||!ExePath(raw[3])||
               (raw[4]!="0"&&raw[4]!="1")||raw[5].Length!=1||raw[6].Length!=1||
               raw[5][0]<'0'||raw[5][0]>'3'||raw[6][0]<'0'||raw[6][0]>'3'||
               !ValidParents(raw[7])||((raw[5][0]^raw[6][0])&2)!=0)return null;
            return raw;
        }
    }
    UpgradePlan ReadPlan(){
        if(HasUpdateRecord()){
            var raw=Receipt();
            if(raw==null||!Same(raw[3],Source))return null;
            return new UpgradePlan(Prior(KnownRelease(raw[0]),raw[2]),this,raw[4]=="1",raw[7],
                                   raw[5][0]-'0',raw[6][0]-'0',true);
        }
        using(var product=user.OpenSubKey(Product)){
            var release=KnownRelease(Value(product,"DisplayVersion"));
            if(release==null)return null;
            var prior=Prior(release,Value(product,"SettingsApp"));
            if(!prior.ProductOwned()||!prior.MatchesFile(prior.Helper,RemovalFile))return null;
            var state=prior.LocalState();
            // A user can move the old EXE before opening the new one. Permit
            // this only while the complete old installation still exists.
            bool on=state==InstallState.Registered||
                (state==InstallState.Repair&&prior.RecoveryRequired()&&prior.DllMatches()&&
                 prior.Menus().All(p=>p.Owned(user)));
            if(on){
                using(var c=user.OpenSubKey(prior.ClassPath))if(!Same(Value(c,"SettingsApp"),prior.Source))return null;
            }else if(state!=InstallState.Ready||Present(prior.Dll))return null;
            if(Present(Dll)||Present(Helper))return null;
            int dirs=(int)product.GetValue("CreatedDirectories");
            string mask=Value(product,"CreatedParents");
            if(prior.Parents.Length<Parents.Length){
                // Old versions released all unused parents when switched off.
                // Keep their exact mask prefix even if the old app was moved.
                if(Extensions.Skip(prior.Extensions.Count()).Any(ext=>
                    Exists(machine,FileMenu+ext+UseCover)||Exists(user,FileMenu+ext+UseCover)))return null;
                mask+=new string(Parents.Skip(prior.Parents.Length).Select(p=>on&&!Exists(user,p)?'1':'0').ToArray());
            }
            return new UpgradePlan(prior,this,on,mask,
                                   dirs,(dirs&2)|(Directory.Exists(Bin)?0:1),false);
        }
    }
    InstallState? UpdateState(){
        if(HasUpdateRecord())return ReadPlan()?.State??InstallState.Conflict;
        using(var product=user.OpenSubKey(Product)){
            string number=Value(product,"DisplayVersion");
            if(number==null||number==BuildVersion)return null;
            if(Value(product,"FolderFrameOwner")!="FolderFrame.Explorer."+number)return null;
            System.Version other;
            if(System.Version.TryParse(number,out other)&&other>new System.Version(BuildVersion))
                return InstallState.Newer;
            if(KnownRelease(number)==null)return InstallState.Conflict;
        }
        return ReadPlan()?.State??InstallState.Conflict;
    }
    void Remember(UpgradePlan plan){
        using(var k=user.CreateSubKey(Preference)){
            if(k.GetValue(UpdateRecord)!=null)throw new InstallIOException("An update is already in progress.");
            k.SetValue(UpdateRecord,plan.Receipt,RegistryValueKind.MultiString);
            k.Flush();
        }
    }
    void ForgetRecord(UpgradePlan plan){
        var actual=Receipt();
        if(actual==null||!plan.Receipt.SequenceEqual(actual))throw new InstallIOException("Update details changed. Reopen FolderFrame and review the update.");
        using(var k=user.OpenSubKey(Preference,true))k.DeleteValue(UpdateRecord,true);
    }
    // Keep an incomplete write out of the installed paths, including if
    // setup stops abruptly. Mark only the newly-created, exclusive file for
    // removal on close. Clear that mark after it passes the full hash check.
    void PublishComponent(string name,string path,Action<int> checkpoint){
        var data=Resource(name);
        string temporary=Path.Combine(Bin,Guid.NewGuid().ToString("N")+".tmp");
        const uint ReadWriteDelete=0xC0010000u,CreateNew=1,Normal=0x80;
        if(temporary.Length>=260)throw new InstallIOException("The folder path is too long. Extract FolderFrame to a folder with a shorter path.");
        using(var h=CreateFile(temporary,ReadWriteDelete,0,IntPtr.Zero,CreateNew,Normal,IntPtr.Zero)){
            if(h.IsInvalid)throw new InstallIOException("FolderFrame couldn’t prepare a file for the update. Check that you can save files in this folder.");
            using(var output=new FileStream(h,FileAccess.ReadWrite)){
                uint discard=1;
                bool published=false;
                try{
                    if(!SetFileInformationByHandle(h,4,ref discard,4))
                        throw new InstallIOException("Windows can’t remove temporary update files automatically in this folder. Choose another folder on this PC.");
                    int middle=data.Length/2;
                    output.Write(data,0,middle);
                    if(checkpoint!=null){
                        output.Flush(true);
                        checkpoint(name==RemovalFile?42:43);
                    }
                    output.Write(data,middle,data.Length-middle);
                    output.Flush(true);
                    output.Position=0;
                    if(Hash(output)!=ExpectedHash(name))throw new InstallIOException("FolderFrame couldn’t verify an update file. Download and extract the app again.");
                    uint keep=0;
                    if(!SetFileInformationByHandle(h,4,ref keep,4)||!RenameUnsharedFile(h,path))
                        throw new InstallIOException("FolderFrame couldn’t save an update file. Check that you can save files in this folder.");
                    published=true;
                }finally{
                    if(!published)SetFileInformationByHandle(h,4,ref discard,4);
                }
            }
        }
    }
    void Stage(string name,bool resume,Action<int> checkpoint){
        var path=Path.Combine(Bin,name);
        if(!Present(path))PublishComponent(name,path,checkpoint);
        else if(!resume)throw new InstallIOException("The update folder already contains a file with the same name.");
        if(!MatchesFile(path,name))throw new InstallIOException("FolderFrame couldn’t verify a new file. Download and extract the app again.");
    }
    FileStream PinComponent(string name,bool retire){
        string path=Path.Combine(Bin,name);
        if(!LocalFile(path))throw new InstallIOException("A required file is missing. Extract all the files and try again.");
        var h=CreateFile(path,retire?0x80010000u:0x80000000u,1,IntPtr.Zero,3,0x00200000,IntPtr.Zero);
        try{
            Tags t;
            if(h.IsInvalid||!GetFileInformationByHandleEx(h,9,out t,8)||
               (t.Attributes&(uint)(FileAttributes.Directory|FileAttributes.Offline|FileAttributes.ReparsePoint|FileAttributes.ReadOnly))!=0)
                throw new InstallIOException("A file is in use or protected. Close the older version of FolderFrame and try again.");
            var file=new FileStream(h,FileAccess.Read);
            try{
                if(file.Length>16*1024*1024||Hash(file)!=ExpectedHash(name))
                    throw new InstallIOException("A FolderFrame file changed during the update. Reopen the app and try again.");
                return file;
            }catch{file.Dispose();throw;}
        }catch{h.Dispose();throw;}
    }
    // Called from an explicit confirmation only. No downloaded setup is run
    // or deleted. The two version-specific locks also cover 0.5.1 recovery.
    internal bool Update(InstallState expected,Action<int> checkpoint=null,bool restoreOnMissing=false){
        if(Compatibility.WrongArchitecture)throw new InstallStateException(Compatibility.ArchitectureWarning);
        if(!IsUpdate(expected)||previous!=null)throw new InvalidOperationException();
        var proposed=ReadPlan();
        if(proposed==null||proposed.State!=expected)throw new InstallIOException("Reopen FolderFrame to review this update.");
        using(var original=new ChangeGuard(proposed.Old.Bin))
        using(var target=new ChangeGuard(Bin)){
            var plan=ReadPlan();
            if(plan==null||plan.State!=expected||!plan.Receipt.SequenceEqual(proposed.Receipt))
                throw new InstallIOException("The installed version changed. Review the update again.");
            if(!IsLocalExe(Source)||!LocalFile(Source)||Same(Source,plan.Old.Helper)||Same(Source,Helper))
                throw new InstallIOException("First, extract FolderFrame to a folder you plan to keep on this PC.");
            ValidateLocal(Bin);
            var steps=new List<Transition>();
            bool recorded=plan.Resume,started=false;
            try{
                plan.Open(steps);
                if(!steps.All(s=>s.Valid(plan.Resume)))throw new InstallIOException("The File Explorer settings no longer match this installation. Reopen FolderFrame and try again.");
                using(var oldHelper=plan.Old.PinComponent(RemovalFile,true))
                using(var oldDll=plan.On?plan.Old.PinComponent(ProviderDll,true):null){
                    if(!recorded){Remember(plan);recorded=true;}
                    started=true;
                    Directory.CreateDirectory(Bin);
                    ValidateLocal(Bin);
                    Stage(RemovalFile,plan.Resume,checkpoint);
                    if(plan.On)Stage(ProviderDll,plan.Resume,checkpoint);
                    using(var newHelper=PinComponent(RemovalFile,false))
                    using(var newDll=plan.On?PinComponent(ProviderDll,false):null){
                        checkpoint?.Invoke(0);
                        plan.StageShellParts(checkpoint);
                        for(int i=0;i<steps.Count;++i){
                            steps[i].Write(true,checkpoint);
                            // Trial builds have more than 41 transitions now.
                            // Keep 42..48 distinct for component staging, item
                            // initialization and extension migration tests.
                            checkpoint?.Invoke(i<41?i+1:i+8);
                        }
                        if(!steps.All(s=>s.Valid(false,true))||!ProductOwned()||
                           LocalState()!=(plan.On?InstallState.Registered:InstallState.Ready))
                            throw new InstallIOException("FolderFrame couldn’t verify the update. Reopen the app and check compatibility.");
                        if(plan.On)SaveMissingReset(restoreOnMissing);
                        ForgetRecord(plan);
                        recorded=false;
                    }
                }
            }catch{
                if(started&&recorded){
                    bool restored=true;
                    foreach(var step in steps.AsEnumerable().Reverse()){
                        try{step.Write(false);}catch{restored=false;}
                    }
                    if(restored&&!steps.All(s=>s.Valid(false)))restored=false;
                    try{if(restored&&!plan.UndoShellParts())restored=false;}catch{restored=false;}
                    if(restored&&steps.All(s=>s.Valid(false))){
                        bool clear=!plan.On||RemoveComponent(ProviderDll);
                        clear=RemoveComponent(RemovalFile)&&clear;
                        if(clear){
                            EmptyBin(plan.NewDirs&1);
                            ForgetRecord(plan);
                            DropEmpty(Preference);
                        }
                    }
                }
                throw;
            }finally{foreach(var step in steps)step.Dispose();}
            // Retire only the old, independently pinned files after commit.
            bool clean=plan.Old.StopAutomatic();
            try{
                if(plan.On&&!plan.Old.ReleaseOldClasses())return false;
                clean=(!plan.On||plan.Old.RemoveComponent(ProviderDll))&&clean;
                clean=plan.Old.RemoveComponent(RemovalFile)&&clean;
                plan.Old.EmptyBin(plan.OldDirs&1);
                return clean;
            }catch(IOException){return false;}
             catch(UnauthorizedAccessException){return false;}
             finally{if(plan.On)Notify();}
        }
    }
}
