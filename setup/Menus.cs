using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using Microsoft.Win32;

// Per-user verbs only. Never modify the file's default verb, ProgID, handler
// for individual file thumbnails, or an existing third-party menu entry.
internal sealed partial class Registration {
    internal string PinId=>identities[1];
    internal string HideId=>identities[2];
    internal string ShowId=>identities[3];
    internal string ClearId=>identities[4];
    internal const string DirectoryMenu=@"Software\Classes\Directory\shell\FolderFrame.";
    internal const string FileMenu=@"Software\Classes\SystemFileAssociations\";
    internal const string UseCover=@"\shell\FolderFrame.UseCover";
    bool LegacyMedia=>Version=="0.5.1"||Version=="0.5.2"||Version=="0.5.3"||Version=="0.5.4";
    IEnumerable<string> Extensions=>LegacyMedia?MediaExtensions.Take(LegacyCount):MediaExtensions;

    // The provider and all four verbs have new COM identities per release.
    // On upgrade only the verb slots and the directory binding stay in place.
    sealed class MenuPart {
        internal readonly string Path;
        internal readonly Dictionary<string,object> Fields,ServerFields;
        readonly string ownerField;
        string Owner=>(string)Fields[ownerField];
        internal bool Class=>ServerFields!=null;
        static Dictionary<string,object> Map()=>new Dictionary<string,object>(StringComparer.OrdinalIgnoreCase);
        static Dictionary<string,object> ServerMap(string dll){
            var values=Map();
            values[""]=dll;
            values["ThreadingModel"]="Apartment";
            return values;
        }
        internal MenuPart(Registration app){
            Path=app.ClassPath;
            ownerField="Owner";
            Fields=Map();
            Fields[ownerField]=app.Owner;
            Fields[""]=Label;
            Fields["SettingsApp"]=app.Source;
            if(app.UsesItemMode)Fields[ItemMode]=1;
            ServerFields=ServerMap(app.Dll);
        }
        internal MenuPart(string owner,string id,string title,string dll,string path=null){
            Path=path??@"Software\Classes\CLSID\"+id;
            ownerField="FolderFrameOwner";
            Fields=Map();
            Fields[ownerField]=owner;
            if(path==null){
                Fields[""]="FolderFrame · "+title;
                ServerFields=ServerMap(dll);
            }else{
                Fields["MUIVerb"]=title;
                Fields["MultiSelectModel"]="Single";
                Fields["NeverDefault"]="";
                Fields["ExplorerCommandHandler"]=id;
            }
        }
        static bool Matches(RegistryKey key,Dictionary<string,object> expected,bool partial,bool child){
            return key!=null&&(partial||key.ValueCount==expected.Count)&&
                key.GetSubKeyNames().All(k=>child&&Same(k,"InprocServer32"))&&
                key.GetValueNames().All(n=>expected.ContainsKey(n)&&
                    key.GetValueKind(n)==(expected[n] is int?RegistryValueKind.DWord:RegistryValueKind.String)&&
                    object.Equals(key.GetValue(n,null,RegistryValueOptions.DoNotExpandEnvironmentNames),expected[n]));
        }
        internal bool Owned(RegistryKey user,bool partial=false){
            using(var key=user.OpenSubKey(Path))return MatchesOpenKey(key,partial);
        }
        internal bool MatchesOpenKey(RegistryKey key,bool partial=false){
            if(Value(key,ownerField)!=Owner||!Matches(key,Fields,partial,Class))return false;
            if(!Class)return true;
            using(var server=key.OpenSubKey("InprocServer32"))
                return server==null?partial:Matches(server,ServerFields,partial,false);
        }
        static void Fill(RegistryKey key,Dictionary<string,object> values,bool server){
            if(!Matches(key,values,true,server))throw new InstallIOException("A File Explorer extension setting has changed. Reopen FolderFrame and try again.");
            foreach(var pair in values){
                if(key.GetValue(pair.Key,null,RegistryValueOptions.DoNotExpandEnvironmentNames)==null)
                    key.SetValue(pair.Key,pair.Value,pair.Value is int?RegistryValueKind.DWord:RegistryValueKind.String);
            }
        }
        internal void Register(RegistryKey user,RegistryKey machine,List<MenuPart> made,Action<int> checkpoint=null){
            if(Exists(user,Path)||Exists(machine,Path))throw new InstallStateException("This command is already in use in File Explorer.");
            using(var key=user.CreateSubKey(Path)){
                if(key.ValueCount!=0||key.SubKeyCount!=0)throw new InstallStateException("A File Explorer command changed. Reopen FolderFrame and try again.");
                key.SetValue(ownerField,Owner);
                made.Add(this);
                checkpoint?.Invoke(46);
            }
            Complete(user);
        }
        // Resume only fields from this build. Never overwrite an unexpected
        // value, subclass, server location, registry type or ownership marker.
        internal void Complete(RegistryKey user){
            if(!Owned(user,true))throw new InstallIOException("A new File Explorer command changed during the update. Try again.");
            using(var key=user.OpenSubKey(Path,true)){
                Fill(key,Fields,Class);
                if(Class)using(var server=key.CreateSubKey("InprocServer32"))Fill(server,ServerFields,false);
            }
            if(!Owned(user))throw new InstallIOException("FolderFrame couldn’t verify a new File Explorer command. Run the compatibility check.");
        }
        internal bool Drop(RegistryKey user,bool partial){
            if(!Owned(user,partial))return false;
            if(Class)user.DeleteSubKey(Path+@"\InprocServer32",false);
            user.DeleteSubKey(Path,false);
            return true;
        }
    }
    IEnumerable<MenuPart> ShellParts(){
        yield return new MenuPart(this);
        foreach(var p in Menus())yield return p;
    }
    // Called only after binding and verbs point to the new version. Do not
    // retire the old DLL if an edited registration still requires it.
    bool ReleaseOldClasses(){
        using(var key=user.OpenSubKey(Binding))if(Same(Value(key,""),Id))return false;
        foreach(var verb in Menus().Where(p=>!p.Class)){
            using(var key=user.OpenSubKey(verb.Path)){
                string handler=Value(key,"ExplorerCommandHandler");
                if(identities.Any(guid=>Same(guid,handler)))return false;
            }
        }
        foreach(var part in ShellParts().Where(p=>p.Class)){
            if(Exists(user,part.Path)&&!part.Drop(user,false))return false;
        }
        return true;
    }
    // Cache only this immutable version's expected paths and values. Never
    // retain a live key, lookup result, installed-file digest or user choice.
    readonly Lazy<MenuPart[]> definitions;
    IEnumerable<MenuPart> Menus()=>definitions.Value;
    IEnumerable<MenuPart> DescribeMenus(){
        const string pin="Use as folder cover",hide="Hide folder preview",show="Show folder preview",clear="Choose automatically";
        yield return new MenuPart(Owner,PinId,pin,Dll);
        yield return new MenuPart(Owner,HideId,hide,Dll);
        yield return new MenuPart(Owner,ShowId,show,Dll);
        yield return new MenuPart(Owner,ClearId,clear,Dll);
        foreach(var ext in Extensions)yield return new MenuPart(Owner,PinId,pin,Dll,FileMenu+ext+UseCover);
        yield return new MenuPart(Owner,HideId,hide,Dll,DirectoryMenu+"Hide");
        yield return new MenuPart(Owner,ShowId,show,Dll,DirectoryMenu+"Show");
        yield return new MenuPart(Owner,ClearId,clear,Dll,DirectoryMenu+"Automatic");
    }
    bool InspectMenus(out bool any,out bool complete){
        any=false;
        complete=true;
        foreach(var part in Menus()){
            if(Exists(machine,part.Path))return false;
            using(var key=user.OpenSubKey(part.Path)){
                if(key==null){complete=false;continue;}
                if(!part.MatchesOpenKey(key))return false;
                any=true;
            }
        }
        return true;
    }
    bool AnyMenu()=>Menus().Any(p=>p.Owned(user));
    bool MenuReference(){
        foreach(var p in Menus()){
            using(var key=user.OpenSubKey(p.Path)){
                if(key==null)continue;
                if(p.Class){
                    using(var server=key.OpenSubKey("InprocServer32"))if(Same(Value(server,""),Dll))return true;
                }else{
                    string id=Value(key,"ExplorerCommandHandler");
                    if(Same(id,PinId)||Same(id,HideId)||Same(id,ShowId)||Same(id,ClearId))return true;
                }
            }
        }
        return false;
    }
    void DropMenus(IEnumerable<MenuPart> parts,bool partial,ref bool changed){
        foreach(var menu in parts.Where(p=>!p.Class))if(menu.Drop(user,partial))changed=true;
        // Keep the COM classes if an edited command still refers to them.
        foreach(var p in Menus().Where(p=>!p.Class))using(var k=user.OpenSubKey(p.Path)){
            string id=Value(k,"ExplorerCommandHandler");
            if(Same(id,PinId)||Same(id,HideId)||Same(id,ShowId)||Same(id,ClearId))return;
        }
        foreach(var menu in parts.Where(p=>p.Class))if(menu.Drop(user,partial))changed=true;
    }
}
