#pragma once
#include "ShellPreview.h"
#include "DirectoryId.h"
#include "SavedPreview.h"

namespace ff {
// Read once per view or batch, outside the Explorer menu and render paths.
// Don't re-extract saved pictures when the user only wants icons.
inline bool PreviewAllowed(){
    SHELLFLAGSTATE flags{};
    SHGetSettings(&flags,SSF_ICONSONLY);
    if(flags.fIconsOnly)return false;
    // Match the settings app even if the Shell's cached preference has not
    // caught up with a recent change. Read only on a batch or setting change.
    auto enabled=[](PCWSTR key,PCWSTR name){
        DWORD value=0,bytes=sizeof(value);
        return RegGetValueW(HKEY_CURRENT_USER,key,name,RRF_RT_REG_DWORD,nullptr,&value,&bytes)==ERROR_SUCCESS&&value==1;
    };
    return !enabled(L"Software\\Microsoft\\Windows\\CurrentVersion\\Policies\\Explorer",L"DisableThumbnails")&&
           !enabled(L"Software\\Microsoft\\Windows\\CurrentVersion\\Explorer\\Advanced",L"IconsOnly");
}
// An opaque RGB conversion can happen at ANY skipped cache tier. Asking
// the shell for one pixel above the last returned size advances to the next
// tier on Windows 11. Do not assume intermediate sizes or a display scale.
// Only the anchor uses FORCEEXTRACTION: forcing a second tier evicts it.
constexpr UINT coverPivot=256;
constexpr unsigned maxTierSteps=4;
inline HRESULT ExtendCover(IThumbnailCache* cache,IShellItem* item,UINT from,UINT target){
    target=RenderSide(target);
    for(unsigned n=0;n<maxTierSteps&&from<target;++n){
        Ref<ISharedBitmap> next;
        UINT requested=from+1;
        auto hr=cache->GetThumbnail(item,requested,WTS_EXTRACT,&next.p,nullptr,nullptr);
        if(FAILED(hr)||!next.p)return FAILED(hr)?hr:E_FAIL;
        SIZE actual{};
        if(FAILED(next->GetSize(&actual))||actual.cx!=actual.cy||actual.cx<LONG(requested))break;
        from=UINT(actual.cx);
        // Exact-size services should not be asked for every single pixel.
        if(from==requested)break;
    }
    if(from>=target)return S_OK;
    Ref<ISharedBitmap> large;
    return cache->GetThumbnail(item,target,WTS_EXTRACT,&large.p,nullptr,nullptr);
}
inline HRESULT RebuildCover(IThumbnailCache* cache,IShellItem* item,UINT side,UINT* restore){
    if(side>coverPivot&&ProviderEnabled()){
        Ref<ISharedBitmap> pivotBitmap;
        auto hr=cache->GetThumbnail(item,coverPivot,WTS_FORCEEXTRACTION,&pivotBitmap.p,nullptr,nullptr);
        if(SUCCEEDED(hr)&&pivotBitmap.p){
            SIZE base{};
            UINT start=coverPivot;
            if(SUCCEEDED(pivotBitmap->GetSize(&base))&&base.cx==base.cy&&base.cx>LONG(coverPivot))
                start=UINT(base.cx);
            if(start>=side)return S_OK;
            // A burst gives transparent medium copies priority over adding
            // the large copies back. Return only a size, never a bitmap.
            if(restore){*restore=side;return S_OK;}
            return ExtendCover(cache,item,start,side);
        }
    }
    Ref<ISharedBitmap> latest;
    return cache->GetThumbnail(item,side,WTS_FORCEEXTRACTION,&latest.p,nullptr,nullptr);
}

// In normal refreshes an image may have been overwritten in place with no
// change in the directory timestamp. Preserve the largest cached resolution.
// A native folder can also have perfectly transparent outside pixels. Check
// its flap separately, including when the largest copy is already correct.
// Never prefill a folder on a cache miss.
enum class CoverTask { Refresh, CheckAlpha, RestoreLarge, InspectView };

// An old cache can outlive the high-resolution entry. For a lone RGB
// bitmap, check only the outside rows. Never use the colour of a cover
// photo or the dark bars within a movie as a repair signal.
inline bool OpaqueBlackEdges(saved::Scanlines& rows,ISharedBitmap* image,UINT side){
    if(!image||side<minimumPreviewSide||side>UINT(maximumStoredSide))return false;
    HBITMAP handle=nullptr;
    if(FAILED(image->GetSharedBitmap(&handle))||!handle)return false;
    DWORD local[256];
    for(unsigned i=0;i<2;++i){
        const auto row=rows.read(handle,side,i?side-1:0,local);
        if(!row)return false;
        for(UINT x=0;x<side;++x)if(row[x]&0xf0f0f0)return false;
    }
    return true;
}
inline HRESULT UpdateCoverCache(IThumbnailCache* cache,saved::Scanlines& rows,IShellItem* item,
                                PCWSTR path,CoverTask task,UINT* restore){
    SIZE size{};
    bool badExterior=false,nativeFlap=false;
    HRESULT hr=S_OK;
    {
        Ref<ISharedBitmap> existing;
        WTS_CACHEFLAGS flags=WTS_DEFAULT;
        hr=cache->GetThumbnail(item,maximumRenderSide,WTS_INCACHEONLY,&existing.p,&flags,nullptr);
        if(FAILED(hr)||!existing.p||!(flags&WTS_CACHED)||FAILED(existing->GetSize(&size))||
           size.cx<LONG(minimumPreviewSide)||size.cx>maximumStoredSide||size.cx!=size.cy)return S_FALSE;
        if(task!=CoverTask::Refresh){
            WTS_ALPHATYPE alpha=WTSAT_UNKNOWN;
            if(FAILED(existing->GetFormat(&alpha)))return S_FALSE;
            if((task==CoverTask::InspectView||task==CoverTask::CheckAlpha)&&alpha==WTSAT_RGB)
                badExterior=OpaqueBlackEdges(rows,existing.p,UINT(size.cx));
            if(task!=CoverTask::RestoreLarge&&alpha==WTSAT_ARGB)
                nativeFlap=saved::hasFlap(rows,existing.p,UINT(size.cx));
            if(!badExterior&&!nativeFlap&&(alpha!=WTSAT_ARGB||
               (task!=CoverTask::RestoreLarge&&size.cx<=LONG(coverPivot))))return S_FALSE;
            if(task==CoverTask::RestoreLarge&&
               (size.cx<LONG(coverPivot)||!restore||UINT(size.cx)>=*restore))return S_FALSE;
        }
    }
    if(task==CoverTask::RestoreLarge){
        // Another client may already have added the large tier, changed
        // the cover or removed it. Only extend a still-valid medium entry.
        if(!restore||*restore<=coverPivot||*restore>UINT(maximumStoredSide)||!ProviderEnabled()||
           !LocalFolder(path)||HasCustomIcon(path))return S_FALSE;
        return ExtendCover(cache,item,UINT(size.cx),*restore);
    }
    if(!badExterior&&!nativeFlap&&(task==CoverTask::CheckAlpha||task==CoverTask::InspectView)){
        // A valid medium and largest image can hide a missing or black
        // intermediate image. INCACHEONLY at a smaller size can create
        // that very defect. EXTRACTDONOTCACHE exposes the original size
        // and LOWQUALITY for a missing tier without writing it.
        UINT requested=coverPivot;
        bool repair=false;
        for(unsigned n=0;n<=maxTierSteps&&requested<UINT(size.cx);++n){
            Ref<ISharedBitmap> layer;
            WTS_CACHEFLAGS flags=WTS_DEFAULT;
            hr=cache->GetThumbnail(item,requested,WTS_EXTRACTDONOTCACHE,&layer.p,&flags,nullptr);
            SIZE actual{};
            WTS_ALPHATYPE alpha=WTSAT_UNKNOWN;
            if(FAILED(hr)||!layer.p||!(flags&WTS_CACHED)||FAILED(layer->GetSize(&actual))||
               FAILED(layer->GetFormat(&alpha))||actual.cx!=actual.cy||
               actual.cx<LONG(minimumPreviewSide)||actual.cx>maximumStoredSide)return S_FALSE;
            if(alpha==WTSAT_RGB){
                repair=OpaqueBlackEdges(rows,layer.p,UINT(actual.cx));
                break;
            }
            if(alpha!=WTSAT_ARGB)return S_FALSE;
            if(flags&WTS_LOWQUALITY){repair=true;break;}
            if(actual.cx<LONG(requested)||actual.cx>=size.cx)break;
            if(saved::hasFlap(rows,layer.p,UINT(actual.cx))){nativeFlap=true;break;}
            if(n&&actual.cx==LONG(requested))break;
            requested=UINT(actual.cx)+1;
        }
        if(!repair&&!nativeFlap)return S_FALSE;
    }
    if(task!=CoverTask::Refresh&&(!ProviderEnabled()||!LocalFolder(path)||HasCustomIcon(path)))return S_FALSE;
    if(nativeFlap&&(!saved::canReplace(path)||!ProviderEnabled()))return S_FALSE;
    return RebuildCover(cache,item,UINT(size.cx),restore);
}
// Reuse the Windows cache interface only inside one synchronous batch on
// one COM thread. Never retain a thumbnail, file path or view item here.
struct CoverBatch {
    Ref<IThumbnailCache> cache;
    saved::Scanlines rows;
    HRESULT update(PCWSTR path,CoverTask task,UINT* restore=nullptr,IShellItem* item=nullptr){
        Ref<IShellItem> local;
        if(!item){
            HRESULT hr=SHCreateItemFromParsingName(path,nullptr,IID_PPV_ARGS(&local.p));
            if(FAILED(hr)||!local.p)return FAILED(hr)?hr:E_FAIL;
            item=local.p;
        }
        if(!cache.p){
            HRESULT hr=CoCreateInstance(CLSID_LocalThumbnailCache,nullptr,CLSCTX_INPROC_SERVER,IID_PPV_ARGS(&cache.p));
            if(FAILED(hr)||!cache.p)return FAILED(hr)?hr:E_FAIL;
        }
        return UpdateCoverCache(cache.p,rows,item,path,task,restore);
    }
};
inline HRESULT RefreshCachedCover(PCWSTR path){
    CoverBatch batch;
    return batch.update(path,CoverTask::Refresh);
}
}
