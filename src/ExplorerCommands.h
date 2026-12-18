#pragma once
#include "ComServer.h"
#include "DirectoryId.h"
#include <BuildVersion.h>
#include "FolderChoices.h"
#include "Refresh.h"
#include <shlwapi.h>

namespace ff {
void ObserveFolderSelection(PCWSTR path);
enum Operation { PinCover, HidePreview, ShowPreview, ClearCover };
struct Verb {
    CLSID id;
    PCWSTR title;
};
constexpr Verb verbs[]={
    {FF_PIN_CLSID,L"Use as folder cover"},
    {FF_HIDE_CLSID,L"Hide folder preview"},
    {FF_SHOW_CLSID,L"Show folder preview"},
    {FF_CLEAR_CLSID,L"Choose automatically"}
};
struct Request {
    Operation op;
    wchar_t dir[MAX_PATH];
    ChoiceKeys keys;
    Pin pin;
    bool select(IShellItemArray* selection,Operation action){
        DWORD count=0;
        Ref<IShellItem> item;
        op=action;
        if(!selection||FAILED(selection->GetCount(&count))||count!=1||
           FAILED(selection->GetItemAt(0,&item.p))||!item.p||!ProviderEnabled())return false;
        if(op!=PinCover){
            if(!FolderPath(item.p,dir))return false;
        }else{
            PWSTR path=nullptr;
            if(FAILED(item->GetDisplayName(SIGDN_FILESYSPATH,&path))||!path)return false;
            bool ok=SUCCEEDED(StringCchCopyW(dir,MAX_PATH,path));
            CoTaskMemFree(path);
            auto last=wcsrchr(dir,L'\\');
            if(!ok||!last||!CoverName(last+1)||
               FAILED(StringCchCopyW(pin.leaf,MAX_PATH,last+1)))return false;
            *last=0;
        }
        if(!LocalFolder(dir)||HasCustomIcon(dir)||!keys.init(dir))return false;
        if(op==PinCover){
            wchar_t file[MAX_PATH]{};
            if(!Join(file,dir,pin.leaf)||!pin.id.read(file,false))return false;
            auto ext=wcsrchr(pin.leaf,L'.');
            return ext&&(!Equal(ext,L".ts")||ContentHeader(file,ext,Format::Video));
        }
        // keys already identifies this folder. Read just the value for this
        // command. Commit still reopens the directory and checks its identity.
        if(op==ClearCover)return keys.pinned(pin,HKEY_CURRENT_USER,choicesKey);
        const bool hidden=keys.hidden(HKEY_CURRENT_USER,choicesKey);
        return op==HidePreview?!hidden:hidden;
    }
    // Never replace a working pin with an unreadable image or a generic video
    // icon. Decode off the menu thread and recheck both identities at commit.
    bool commit(CoverFailure& failure) const {
        wchar_t path[MAX_PATH]{};
        if(op==PinCover){
            if(!ProviderEnabled()||!LocalFolder(dir)||HasCustomIcon(dir))return false;
            Ref<IWICImagingFactory> factory;
            if(!pin.resolve(dir,path)||FAILED(CoCreateInstance(CLSID_WICImagingFactory,
               nullptr,CLSCTX_INPROC_SERVER,IID_PPV_ARGS(&factory.p))))return false;
            auto check=Image(factory.p,path,128,{},FormatOf(wcsrchr(pin.leaf,L'.')),&failure);
            if(!check)return false;
            DeleteObject(check);
        }
        ChoiceKeys current{};
        if(!ProviderEnabled()||!LocalFolder(dir)||HasCustomIcon(dir)||
           !current.init(dir)||wcscmp(keys.hide,current.hide))return false;
        if(op==PinCover)return pin.resolve(dir,path)&&keys.write(keys.pin,&pin,false);
        if(op==ClearCover)return keys.write(keys.pin,nullptr,true);
        return keys.write(keys.hide,nullptr,op==ShowPreview);
    }
};

inline PCWSTR CoverMessage(CoverFailure failure){
    switch(failure){
    case CoverFailure::FileSize:
        return L"This image is larger than 64 MiB. Choose a smaller file. Your previous cover is unchanged.";
    case CoverFailure::Dimensions:
        return L"This image is too large for a folder cover. Choose a lower-resolution image. Your previous cover is unchanged.";
    case CoverFailure::JpegThumbnail:
        return L"This JPEG is over 64 megapixels and has no usable embedded thumbnail. Choose another image. Your previous cover is unchanged.";
    default:
        return L"FolderFrame couldn't use this file as a cover. Your previous cover is unchanged.";
    }
}

// FIFO within this host. Clicking a second cover while a codec is busy must
// leave the most recent choice in place. No permanent thread or file handle.
struct PendingCommand {
    Request request;
    PendingCommand* next;
    static inline SRWLOCK lock=SRWLOCK_INIT;
    static inline PendingCommand *first=nullptr,*last=nullptr;
    static inline unsigned count=0;
    static inline bool running=false;
    static void CALLBACK Execute(PTP_CALLBACK_INSTANCE callback,void* data){
        auto library=static_cast<HMODULE>(data);
        auto hr=CoInitializeEx(nullptr,COINIT_MULTITHREADED);
        for(;;){
            AcquireSRWLockExclusive(&lock);
            auto job=first;
            if(job){
                first=job->next;
                if(!first)last=nullptr;
                --count;
            }else running=false;
            ReleaseSRWLockExclusive(&lock);
            if(!job)break;
            auto& r=job->request;
            CoverFailure failure=CoverFailure::Unavailable;
            if(SUCCEEDED(hr)&&r.commit(failure)){
                RefreshCachedCover(r.dir);
                SHChangeNotify(SHCNE_UPDATEITEM,SHCNF_PATHW|SHCNF_FLUSHNOWAIT,r.dir,nullptr);
            }else if(ProviderEnabled()){
                MessageBoxExW(nullptr,r.op==PinCover?CoverMessage(failure):
                    L"FolderFrame couldn't update this folder. Check that it's still available.",
                    L"FolderFrame",MB_OK|MB_ICONINFORMATION,0x0409);
            }
            HeapFree(GetProcessHeap(),0,job);
        }
        if(SUCCEEDED(hr))CoUninitialize();
        FreeLibraryWhenCallbackReturns(callback,library);
        InterlockedDecrement(&instances);
    }
    static HRESULT post(const Request& r){
        auto job=static_cast<PendingCommand*>(HeapAlloc(GetProcessHeap(),HEAP_ZERO_MEMORY,sizeof(PendingCommand)));
        if(!job)return E_OUTOFMEMORY;
        job->request=r;
        HRESULT hr=S_OK;
        AcquireSRWLockExclusive(&lock);
        if(count>=32)hr=HRESULT_FROM_WIN32(ERROR_BUSY);
        else if(!running){
            HMODULE module=nullptr;
            if(!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS,
                 reinterpret_cast<PCWSTR>(&Execute),&module))hr=E_FAIL;
            else {
                InterlockedIncrement(&instances);
                if(!TrySubmitThreadpoolCallback(Execute,module,nullptr)){
                    InterlockedDecrement(&instances);
                    FreeLibrary(module);
                    hr=E_FAIL;
                }
            }
        }
        if(SUCCEEDED(hr)){
            running=true;
            if(last)last->next=job;
            else first=job;
            last=job;
            ++count;
        }
        ReleaseSRWLockExclusive(&lock);
        if(FAILED(hr))HeapFree(GetProcessHeap(),0,job);
        return hr;
    }
};

template<Operation op>
class ExplorerCommand final:public IExplorerCommand,public Counted<ExplorerCommand<op>> {
    using Counted<ExplorerCommand<op>>::retain;
    using Counted<ExplorerCommand<op>>::release;
public:
    REF_METHODS
    HR QueryInterface(REFIID iid,void** out) override{
        if(!out)return E_POINTER;
        *out=nullptr;
        if(iid==IID_IUnknown||iid==IID_IExplorerCommand)*out=static_cast<IExplorerCommand*>(this);
        QI_END
    }
    HR GetTitle(IShellItemArray*,PWSTR* title) override{
        if(!title)return E_POINTER;
        *title=nullptr;
        return SHStrDupW(verbs[op].title,title);
    }
    HR GetIcon(IShellItemArray*,PWSTR* icon) override{
        if(!icon)return E_POINTER;
        *icon=nullptr;
        return E_NOTIMPL;
    }
    HR GetToolTip(IShellItemArray*,PWSTR* tip) override{
        if(!tip)return E_POINTER;
        *tip=nullptr;
        return E_NOTIMPL;
    }
    HR GetCanonicalName(GUID* id) override{
        if(!id)return E_POINTER;
        *id=verbs[op].id;
        return S_OK;
    }
    HR GetState(IShellItemArray* selection,BOOL slow,EXPCMDSTATE* state) override{
        if(!state)return E_POINTER;
        *state=ECS_HIDDEN;
        if(!selection)return S_OK;
        if(!slow)return E_PENDING;
        Request r{};
        if(r.select(selection,op)){
            *state=ECS_ENABLED;
            // Only one enabled verb signals a non-hidden folder. Checking the
            // cache or looking for media on the menu thread would block it.
            if constexpr(op==HidePreview)ObserveFolderSelection(r.dir);
        }
        return S_OK;
    }
    HR Invoke(IShellItemArray* selection,IBindCtx*) override{
        Request r{};
        if(!r.select(selection,op))return E_INVALIDARG;
        return PendingCommand::post(r);
    }
    HR GetFlags(EXPCMDFLAGS* flags) override{
        if(!flags)return E_POINTER;
        *flags=ECF_DEFAULT;
        return S_OK;
    }
    HR EnumSubCommands(IEnumExplorerCommand** out) override{
        if(!out)return E_POINTER;
        *out=nullptr;
        return E_NOTIMPL;
    }
};
}
