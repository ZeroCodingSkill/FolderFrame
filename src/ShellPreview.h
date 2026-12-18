#pragma once
#include "Preview.h"
#include <shlobj.h>
#include <thumbcache.h>

namespace ff {
// Let Windows own the returned COM object, so no callback into this module is
// needed for thumbnails that outlive a settings change.
inline HRESULT Share(HBITMAP image,ISharedBitmap** target) {
    if(!image)return E_INVALIDARG;
    if(!target){DeleteObject(image);return E_POINTER;}
    *target=nullptr;
    Ref<ISharedBitmap> result;
    HRESULT hr=CoCreateInstance(CLSID_SharedBitmap,nullptr,CLSCTX_INPROC_SERVER,IID_PPV_ARGS(&result.p));
    if(SUCCEEDED(hr))hr=result->InitializeBitmap(image,WTSAT_ARGB);
    if(FAILED(hr)){ DeleteObject(image);return hr; }
    *target=result.p;
    result.p=nullptr;
    return S_OK;
}
inline bool FolderAttributes(IShellItem* item) {
    if(!item)return false;
    constexpr SFGAOF wanted=SFGAO_FOLDER|SFGAO_FILESYSTEM;
    SFGAOF attrs=0;
    if(FAILED(item->GetAttributes(wanted|SFGAO_LINK|SFGAO_HIDDEN|SFGAO_SYSTEM|SFGAO_STREAM,&attrs))||
       (attrs&wanted)!=wanted || (attrs&(SFGAO_LINK|SFGAO_HIDDEN|SFGAO_SYSTEM|SFGAO_STREAM)))return false;
    return true;
}
inline bool DrivePath(IShellItem* item,wchar_t* path) {
    PWSTR name=nullptr;
    if(FAILED(item->GetDisplayName(SIGDN_FILESYSPATH,&name))||!name)return false;
    bool ok=SUCCEEDED(StringCchCopyW(path,MAX_PATH,name));
    CoTaskMemFree(name);
    return ok && path[0] && path[1]==L':' && path[2]==L'\\' && path[3];
}
inline bool FolderPath(IShellItem* item,wchar_t* path) {
    return FolderAttributes(item)&&DrivePath(item,path);
}
// The cache-only and fast paths must never block on an image decoder.
// S_FALSE delegates to the original Windows provider with untouched outputs.
inline HRESULT TryFolder(IShellItem* item,UINT side,WTS_FLAGS flags,ISharedBitmap** out,
                         WTS_CACHEFLAGS* quality,WTS_THUMBNAILID* id,const Options& opt) {
    if(!out||side<minimumPreviewSide||(flags&WTS_REQUIRESURROGATE))return S_FALSE;
    wchar_t dir[MAX_PATH]{};
    if(!FolderPath(item,dir))return S_FALSE;
    if(flags & (WTS_INCACHEONLY|WTS_FASTEXTRACT)){
        *out=nullptr;
        if(quality)*quality=WTS_DEFAULT;
        if(id)ZeroMemory(id,sizeof(*id));
        return (flags&WTS_INCACHEONLY)?WTS_E_FAILEDEXTRACTION:WTS_E_FASTEXTRACTIONNOTSUPPORTED;
    }
    auto bmp=Preview(dir,side,opt);
    if(!bmp)return S_FALSE;
    ISharedBitmap* result=nullptr;
    if(FAILED(Share(bmp,&result)))return S_FALSE;
    *out=result;
    if(quality)*quality=WTS_DEFAULT;
    // This surface isn't written to the global Windows thumbnail cache.
    if(id)ZeroMemory(id,sizeof(*id));
    return S_OK;
}
}
