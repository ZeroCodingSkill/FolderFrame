// File Explorer asks for ordinary filesystem folders at their original paths.
// Membership of a Windows library is irrelevant.
#include "ShellPreview.h"
#ifndef FF_OBSERVED
#include "Recovery.h"
#define FF_QUEUE_RECOVERY
#endif
#include "DirectoryId.h"
#include "DirectoryWatch.h"
#include "Visible.h"
#include "ExplorerCommands.h"

namespace ff {
static DirectoryWatch<> updates;
void ObserveFolderSelection(PCWSTR path){updates.Selected(path);}
// A directory is a shell item, not a file stream. Advertising a stream
// initializer can prevent the shell from calling the item initializer.
class DirectoryCover final:public IInitializeWithItem,public IThumbnailProvider,
                           public Counted<DirectoryCover> {
    wchar_t dir[MAX_PATH]{};
    FolderChoices initial{};
    Choice selected{};
    Ref<IWICBitmap> content;
    FILETIME stamp{};
    ULONGLONG scanned=0;
    // If a directory has no readable preview, decline during initialization.
    // On the tested shell, waiting until GetThumbnail loses the native fallback.
    // Keep no file handles. GetThumbnail will recheck the live folder.
    bool hasPreview(PCWSTR path){
        initial.read(path);
        if(initial.hidden)return !HasCustomIcon(path);
        WIN32_FILE_ATTRIBUTE_DATA data{};
        if(!GetFileAttributesExW(path,GetFileExInfoStandard,&data))return false;
        stamp=data.ftLastWriteTime;
        scanned=GetTickCount64();
        return TryCover(path,initial,[&](IWICImagingFactory* factory,PCWSTR file,const Choice& choice){
            Ref<IWICBitmapDecoder> decoder;
            Ref<IWICBitmapFrameDecode> frame;
            if(!CoverSource(factory,file,choice.format,decoder,frame,content))return false;
            if(content.p)scanned=GetTickCount64();
            selected=choice;
            return true;
        });
    }
    // Reuse a file content thumbnail once if its file is still current.
    // A photograph is decoded from its original file for the requested size.
    HBITMAP initialImage(UINT side){
        auto start=scanned;
        scanned=0;
        if(!start||GetTickCount64()-start>250||!LocalFolder(dir)||HasCustomIcon(dir))return nullptr;
        WIN32_FILE_ATTRIBUTE_DATA data{};
        wchar_t file[MAX_PATH]{};
        if(!GetFileAttributesExW(dir,GetFileExInfoStandard,&data)||
           CompareFileTime(&stamp,&data.ftLastWriteTime)||!Join(file,dir,selected.name)||
           !GetFileAttributesExW(file,GetFileExInfoStandard,&data)||
           (data.dwFileAttributes&(skip|FILE_ATTRIBUTE_DIRECTORY))||
           CompareFileTime(&selected.time,&data.ftLastWriteTime))return nullptr;
        Ref<IWICImagingFactory> factory;
        if(FAILED(CoCreateInstance(CLSID_WICImagingFactory,nullptr,CLSCTX_INPROC_SERVER,IID_PPV_ARGS(&factory.p)))||!factory.p)return nullptr;
        return content.p?Compose(factory.p,content.p,side,{}):Image(factory.p,file,side,{},selected.format);
    }
public:
    REF_METHODS
    HR QueryInterface(REFIID iid,void** out) override{
        if(!out)return E_POINTER;
        *out=nullptr;
        if(iid==IID_IUnknown||iid==IID_IThumbnailProvider)*out=static_cast<IThumbnailProvider*>(this);
        if(iid==IID_IInitializeWithItem)*out=static_cast<IInitializeWithItem*>(this);
        QI_END
    }
    HR Initialize(IShellItem* item,DWORD) override{
        if(!item)return E_INVALIDARG;
        if(dir[0])return HRESULT_FROM_WIN32(ERROR_ALREADY_INITIALIZED);
        wchar_t path[MAX_PATH]{};
        if(!ProviderEnabled()||!FolderPath(item,path))return E_NOINTERFACE;
        const auto drive=VolumeKind(path);
        if(!LocalVolume(drive,true)||!LocalDirectoryPath(path))return E_NOINTERFACE;
        // Empty albums also need an update when their first picture arrives.
        updates.Note(path,drive);
        if(!hasPreview(path))return E_NOINTERFACE;
        return StringCchCopyW(dir,MAX_PATH,path);
    }
    HR GetThumbnail(UINT side,HBITMAP* bitmap,WTS_ALPHATYPE* alpha) override{
        if(bitmap)*bitmap=nullptr;
        if(alpha)*alpha=WTSAT_UNKNOWN;
        if(!bitmap||!alpha)return E_POINTER;
        if(!dir[0])return E_UNEXPECTED;
        if(side<minimumPreviewSide)return E_INVALIDARG;
        side=RenderSide(side);
        if(!ProviderEnabled()||!LocalFolder(dir))return WTS_E_FAILEDEXTRACTION;
        FolderChoices current{};
        current.read(dir);
        // A click can land between Initialize and GetThumbnail without
        // changing any file timestamps. Never reuse the old cover then.
        if(!current.hidden&&current.same(initial))*bitmap=initialImage(side);
        if(content.p){content.p->Release();content.p=nullptr;}
        if(!*bitmap)*bitmap=RenderCover(dir,side,current);
        if(!*bitmap)return WTS_E_FAILEDEXTRACTION;
        // A slow decoder can finish after removal or an upgrade. Do not
        // publish the old provider's bitmap into the newly cleared cache.
        if(!OwnsDirectoryBinding()){
            DeleteObject(*bitmap);
            *bitmap=nullptr;
            return WTS_E_FAILEDEXTRACTION;
        }
        updates.Rendered(dir,side);
        *alpha=WTSAT_ARGB;
        return S_OK;
    }
};
}
extern "C" HRESULT WINAPI DllCanUnloadNow(){
    return ff::IsIdle()?S_OK:S_FALSE;
}
// Called only by a short-lived setup worker after a registration change.
// No Explorer view enumeration occurs during normal thumbnail requests.
extern "C" __declspec(dllexport) int WINAPI RefreshOpenFolderViews(BOOL enabled){
    auto hr=CoInitializeEx(nullptr,COINIT_APARTMENTTHREADED);
    if(FAILED(hr))return -1;
    ff::VisibleRefresh refresh(enabled!=FALSE);
    int result=refresh.current()?refresh.openWindows():-1;
    CoUninitialize();
    return result;
}
extern "C" HRESULT WINAPI DllGetClassObject(REFCLSID id,REFIID iid,void** out){
    if(!out)return E_POINTER;
    *out=nullptr;
    if(id==ff::verbs[ff::PinCover].id)return ff::CreateFactory<ff::ExplorerCommand<ff::PinCover>>(iid,out);
    if(id==ff::verbs[ff::HidePreview].id)return ff::CreateFactory<ff::ExplorerCommand<ff::HidePreview>>(iid,out);
    if(id==ff::verbs[ff::ShowPreview].id)return ff::CreateFactory<ff::ExplorerCommand<ff::ShowPreview>>(iid,out);
    if(id==ff::verbs[ff::ClearCover].id)return ff::CreateFactory<ff::ExplorerCommand<ff::ClearCover>>(iid,out);
    if(id!=ff::directoryId)return CLASS_E_CLASSNOTAVAILABLE;
    return ff::CreateFactory<ff::DirectoryCover>(iid,out);
}
