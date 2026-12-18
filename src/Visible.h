#pragma once
#include "Refresh.h"
#include "DirectoryId.h"
#include <exdisp.h>
#include "ShellIds.h"
#include <servprov.h>

namespace ff {
// The settings worker and the automatic repair use exactly the same
// visible-item filter. The observer also handles removable local drives.
inline bool PreviewView(IFolderView2* view){
    FOLDERVIEWMODE mode{};
    int size=0;
    if(!view||FAILED(view->GetViewModeAndIconSize(&mode,&size))||size<int(minimumPreviewSide)||
       mode==FVM_DETAILS||mode==FVM_LIST||mode==FVM_SMALLICON)return false;
    return PreviewAllowed();
}
inline bool VisibleDirectory(IFolderView2* view,int index,wchar_t* directory,bool removable,Ref<IShellItem>& item){
    if(FAILED(view->GetItem(index,IID_PPV_ARGS(&item.p)))||!item.p)return false;
    // Resolve the path once. Reject remote drives before asking the shell
    // for attributes. Pass this very item to the cache for the visible row.
    return DrivePath(item.p,directory)&&LocalVolume(VolumeKind(directory),removable)&&
           FolderAttributes(item.p)&&LocalDirectoryPath(directory)&&!HasCustomIcon(directory);
}

// Each pass holds at most one real path, for the duration of that check.
// A new view gets a fresh cursor. Normal misses and intact covers do not
// trigger a notification or a forced decode.
struct RepairPage {
    int previous=-1;
    unsigned examined=0,eligible=0,repaired=0,errors=0;
    bool more(IFolderView2* view,const int* indexes,unsigned length,unsigned limit){
        // open() already validated this view for the first batch.
        if(!ProviderEnabled()||(examined&&!PreviewView(view)))return false;
        auto start=GetTickCount64();
        unsigned batch=0;
        CoverBatch covers;
        do{
            int index=-1;
            if(indexes){
                if(examined>=length)return false;
                index=indexes[examined];
            }else if(examined>=limit||view->GetVisibleItem(previous,FALSE,&index)!=S_OK||
                     index<=previous)return false;
            previous=index;
            ++examined;
            ++batch;
            wchar_t directory[MAX_PATH]{};
            Ref<IShellItem> item;
            if(!VisibleDirectory(view,index,directory,true,item))continue;
            if(!ProviderEnabled())return false;
            ++eligible;
            auto hr=covers.update(directory,CoverTask::InspectView,nullptr,item.p);
            if(FAILED(hr))++errors;
            if(hr!=S_OK)continue;
            ++repaired;
            SHChangeNotify(SHCNE_UPDATEITEM,SHCNF_PATHW|SHCNF_FLUSHNOWAIT,directory,nullptr);
        }while(batch<32&&GetTickCount64()-start<65);
        return true;
    }
};

// A registration change can leave items in open views showing a cached
// picture without ever activating a thumbnail provider. Work only on local
// folder entries that Windows already lists as visible. No directory crawl.
struct VisibleRefresh {
    bool enabled;
    ULONGLONG start=GetTickCount64();
    unsigned examined=0,updated=0,notified=0;
    explicit VisibleRefresh(bool on):enabled(on){}
    bool current() const {
        return enabled?ProviderEnabled():BindingRemoved();
    }
    bool available() const {
        return examined<128&&notified<64&&GetTickCount64()-start<2600;
    }
    void visit(IFolderView2* view){
        if(!current()||!PreviewView(view))return;
        CoverBatch covers;
        int previous=-1;
        while(available()){
            int index=-1;
            if(view->GetVisibleItem(previous,FALSE,&index)!=S_OK||index<=previous)break;
            previous=index;
            ++examined;
            wchar_t directory[MAX_PATH]{};
            Ref<IShellItem> item;
            if(!VisibleDirectory(view,index,directory,false,item))continue;
            if(!current())break;
            // Windows can drop the cache while retaining the old bitmap
            // in this view. A miss still needs an item invalidation so the
            // view can request a fresh thumbnail. Don't prefill cold items.
            auto result=covers.update(directory,CoverTask::Refresh,nullptr,item.p);
            if(FAILED(result))continue;
            if(result==S_OK)++updated;
            ++notified;
            SHChangeNotify(SHCNE_UPDATEITEM,SHCNF_PATHW|SHCNF_FLUSHNOWAIT,directory,nullptr);
        }
    }
    int openWindows(){
        Ref<IShellWindows> windows;
        LONG count=0;
        auto hr=CoCreateInstance(CLSID_ShellWindows,nullptr,CLSCTX_LOCAL_SERVER,IID_PPV_ARGS(&windows.p));
        if(FAILED(hr)||!windows.p||FAILED(windows->get_Count(&count)))return -1;
        for(LONG i=0;i<count&&i<16&&available();++i){
            VARIANT index{};
            index.vt=VT_I4;
            index.lVal=i;
            Ref<IDispatch> dispatch;
            Ref<IServiceProvider> services;
            Ref<IShellBrowser> browser;
            Ref<IShellView> view;
            Ref<IFolderView2> items;
            HWND window=nullptr;
            if(windows->Item(index,&dispatch.p)!=S_OK||!dispatch.p||
               FAILED(dispatch->QueryInterface(IID_PPV_ARGS(&services.p)))||
               FAILED(services->QueryService(SID_STopLevelBrowser,IID_PPV_ARGS(&browser.p)))||!browser.p||
               FAILED(browser->GetWindow(&window))||!window||!IsWindowVisible(window)||
               IsIconic(GetAncestor(window,GA_ROOT))||FAILED(browser->QueryActiveShellView(&view.p))||!view.p||
               FAILED(view->GetWindow(&window))||!IsWindowVisible(window)||
               FAILED(view->QueryInterface(IID_PPV_ARGS(&items.p))))continue;
            visit(items.p);
        }
        return int(updated);
    }
};
}
