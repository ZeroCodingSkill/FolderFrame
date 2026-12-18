#pragma once
#include "Preview.h"

namespace ff {
// Each value is keyed by the actual directory, not its path or display name.
// A new folder at the same location must not inherit an old cover. The two
// settings are independent, so changing a pin can never undo an explicit hide.
constexpr wchar_t choicesKey[]=L"Software\\FolderFrame\\Folders\\v1";
struct ObjectId {
    DWORD volume,high,low,createdHigh,createdLow;
    bool same(const ObjectId& b) const {
        return volume==b.volume&&high==b.high&&low==b.low&&
               createdHigh==b.createdHigh&&createdLow==b.createdLow;
    }
    bool read(PCWSTR path,bool directory,FILETIME* modified=nullptr){
        auto handle=CreateFileW(path,0,FILE_SHARE_READ|FILE_SHARE_WRITE|FILE_SHARE_DELETE,
            nullptr,OPEN_EXISTING,FILE_FLAG_OPEN_REPARSE_POINT|
                (directory?FILE_FLAG_BACKUP_SEMANTICS:0),nullptr);
        if(handle==INVALID_HANDLE_VALUE)return false;
        BY_HANDLE_FILE_INFORMATION f{};
        bool ok=GetFileInformationByHandle(handle,&f)!=FALSE;
        CloseHandle(handle);
        if(!ok||(f.dwFileAttributes&skip)||bool(f.dwFileAttributes&FILE_ATTRIBUTE_DIRECTORY)!=directory||
           !(f.nFileIndexHigh||f.nFileIndexLow))return false;
        *this={f.dwVolumeSerialNumber,f.nFileIndexHigh,f.nFileIndexLow,
               f.ftCreationTime.dwHighDateTime,f.ftCreationTime.dwLowDateTime};
        if(modified)*modified=f.ftLastWriteTime;
        return true;
    }
};
inline bool CoverName(PCWSTR leaf){
    if(!leaf||!*leaf||wcspbrk(leaf,L"\\/:*?\"<>|"))return false;
    auto dot=wcsrchr(leaf,L'.');
    auto type=FormatOf(dot);
    return dot!=leaf&&(PhotoFormat(type)||type==Format::Video);
}
struct Pin {
    ObjectId id;
    wchar_t leaf[MAX_PATH];
    bool valid() const {
        return leaf[MAX_PATH-1]==0&&CoverName(leaf);
    }
    bool resolve(PCWSTR dir,wchar_t* full) const {
        ObjectId now{};
        return valid()&&Join(full,dir,leaf)&&now.read(full,false)&&id.same(now);
    }
};
static_assert(sizeof(Pin)==540,"FolderFrame v1 pin format");
struct ChoiceKeys {
    wchar_t hide[64],pin[64];
    bool init(PCWSTR dir){
        ObjectId id{};
        return id.read(dir,true)&&init(id);
    }
    bool init(const ObjectId& id){
        if(FAILED(StringCchPrintfW(hide,ARRAYSIZE(hide),L"H-%08lX-%08lX%08lX-%08lX%08lX",
                  id.volume,id.high,id.low,id.createdHigh,id.createdLow)))return false;
        if(FAILED(StringCchCopyW(pin,ARRAYSIZE(pin),hide)))return false;
        pin[0]=L'P';
        return true;
    }
    bool hidden(HKEY key,PCWSTR subkey)const{
        DWORD setting=0,size=sizeof(setting);
        return !RegGetValueW(key,subkey,hide,RRF_RT_REG_DWORD,nullptr,&setting,&size)&&setting==1;
    }
    bool pinned(Pin& value,HKEY key,PCWSTR subkey)const{
        DWORD size=sizeof(value);
        return !RegGetValueW(key,subkey,pin,RRF_RT_REG_BINARY,nullptr,&value,&size)&&
               size==sizeof(value)&&value.valid();
    }
    bool write(PCWSTR name,const Pin* photo,bool remove) const {
        if(remove){
            auto e=RegDeleteKeyValueW(HKEY_CURRENT_USER,choicesKey,name);
            return !e||e==ERROR_FILE_NOT_FOUND||e==ERROR_PATH_NOT_FOUND;
        }
        DWORD one=1;
        if(photo)return !RegSetKeyValueW(HKEY_CURRENT_USER,choicesKey,name,REG_BINARY,photo,sizeof(Pin));
        return !RegSetKeyValueW(HKEY_CURRENT_USER,choicesKey,name,REG_DWORD,&one,sizeof(one));
    }
};
struct FolderChoices {
    bool hidden=false,pinned=false;
    Pin pin{};
    bool same(const FolderChoices& other) const {
        return hidden==other.hidden&&pinned==other.pinned&&
               (!pinned||(pin.id.same(other.pin.id)&&!wcscmp(pin.leaf,other.pin.leaf)));
    }
    void read(PCWSTR dir,const ObjectId* known=nullptr){
        HKEY key=nullptr;
        // Most users have no overrides. No extra file handle on that path.
        if(RegOpenKeyExW(HKEY_CURRENT_USER,choicesKey,0,KEY_QUERY_VALUE,&key))return;
        ChoiceKeys names{};
        if(known?names.init(*known):names.init(dir)){
            hidden=names.hidden(key,nullptr);
            pinned=names.pinned(pin,key,nullptr);
        }
        RegCloseKey(key);
    }
};

// A content-free bitmap prevents shell fallback to a preview of the files.
// Never ask the folder for its own icon, which could re-enter this provider.
inline HBITMAP PlainFolder(UINT side){
    if(side<minimumPreviewSide)return nullptr;
    side=RenderSide(side);
    Surface result(side);
    if(!result.bits||!result.bitmap)return nullptr;
    SHSTOCKICONINFO icon{};
    icon.cbSize=sizeof(icon);
    if(SUCCEEDED(SHGetStockIconInfo(SIID_FOLDER,SHGSI_ICONLOCATION,&icon))&&
       icon.szPath[0]&&result.drawIcon(icon.szPath,icon.iIcon)){
        if(result.bits[(side/2)*side+side/2]>>24)return result.take();
    }
    ZeroMemory(result.bits,side*side*4);
    result.back();
    return result.take();
}

// Resolve the exact direct child before any automatic enumeration, even when
// it falls outside the scan limit. Stale and unreadable pins fall back normally.
template<class Accept>
inline bool TryCover(PCWSTR dir,const FolderChoices& choices,Accept accept){
    if(choices.hidden)return false;
    if(choices.pinned){
        if(!LocalFolder(dir)||HasCustomIcon(dir))return false;
        wchar_t full[MAX_PATH]{};
        WIN32_FILE_ATTRIBUTE_DATA d{};
        if(choices.pin.resolve(dir,full)&&GetFileAttributesExW(full,GetFileExInfoStandard,&d)&&
           !(d.dwFileAttributes&(skip|FILE_ATTRIBUTE_DIRECTORY))){
            Choice item{};
            auto dot=wcsrchr(choices.pin.leaf,L'.');
            item.format=FormatOf(dot);
            item.rank=static_cast<unsigned short>(Score(choices.pin.leaf,dot,item.format));
            item.time=d.ftLastWriteTime;
            StringCchCopyW(item.name,MAX_PATH,choices.pin.leaf);
            Ref<IWICImagingFactory> factory;
            if(SUCCEEDED(CoCreateInstance(CLSID_WICImagingFactory,nullptr,CLSCTX_INPROC_SERVER,
                      IID_PPV_ARGS(&factory.p)))&&accept(factory.p,full,item))return true;
        }
    }
    return TryImages(dir,{},accept);
}
inline HBITMAP RenderCover(PCWSTR dir,UINT side,const FolderChoices& choices){
    if(choices.hidden)return LocalFolder(dir)&&!HasCustomIcon(dir)?PlainFolder(side):nullptr;
    HBITMAP out=nullptr;
    TryCover(dir,choices,[&](IWICImagingFactory* factory,PCWSTR path,const Choice& choice){
        out=Image(factory,path,side,{},choice.format);
        return out!=nullptr;
    });
    return out;
}
}
