#pragma once
#include "Visible.h"
#include <uiautomation.h>

namespace ff {
// On Windows 11 the shell's GetVisibleItem can include all uncollapsed
// entries, even those far below the viewport. ItemsView exposes the actual
// on-screen rows with a one-based ItemIndex. Request only numbers and an
// offscreen flag. Never read UI names, invoke controls or scroll a view.
struct Viewport {
    int* indexes=nullptr;
    unsigned length=0;
    PROPERTYID index=0;
    Ref<IUIAutomation> ui;
    Ref<IUIAutomationCacheRequest> request;
    Ref<IUIAutomationCondition> listItems;
    Viewport()=default;
    Viewport(const Viewport&)=delete;
    ~Viewport(){clear();}
    void clear(){
        CoTaskMemFree(indexes);
        indexes=nullptr;
        length=0;
    }
    bool initialize(){
        if(request.p)return true;
        Ref<IUIAutomationRegistrar> registrar;
        UIAutomationPropertyInfo property={ItemIndex_Property_GUID,L"ItemIndex",UIAutomationType_Int};
        if(!index&&SUCCEEDED(CoCreateInstance(CLSID_CUIAutomationRegistrar,nullptr,CLSCTX_INPROC_SERVER,
                                             IID_PPV_ARGS(&registrar.p)))&&registrar.p){
            if(FAILED(registrar->RegisterProperty(&property,&index)))index=0;
        }
        if(!ui.p&&(FAILED(CoCreateInstance(CLSID_CUIAutomation,nullptr,CLSCTX_INPROC_SERVER,
                                          IID_PPV_ARGS(&ui.p)))||!ui.p))return false;
        VARIANT type{};
        type.vt=VT_I4;
        type.lVal=UIA_ListItemControlTypeId;
        if(!listItems.p){
            Ref<IUIAutomationCondition> items,onscreen;
            VARIANT off{};
            off.vt=VT_BOOL;
            off.boolVal=VARIANT_FALSE;
            if(FAILED(ui->CreatePropertyCondition(UIA_ControlTypePropertyId,type,&items.p))||
               !items.p||FAILED(ui->CreatePropertyCondition(UIA_IsOffscreenPropertyId,off,&onscreen.p))||
               !onscreen.p||FAILED(ui->CreateAndCondition(items.p,onscreen.p,&listItems.p))||
               !listItems.p)return false;
        }
        Ref<IUIAutomationCacheRequest> build;
        if(FAILED(ui->CreateCacheRequest(&build.p))||!build.p||
           FAILED(build->put_AutomationElementMode(AutomationElementMode_None))||
           FAILED(build->AddProperty(UIA_IsOffscreenPropertyId))||
           FAILED(build->AddProperty(UIA_PositionInSetPropertyId))||
           (index&&FAILED(build->AddProperty(index))))return false;
        request.p=build.p;
        build.p=nullptr;
        return true;
    }
    static int number(IUIAutomationElement* item,PROPERTYID id){
        if(!id)return 0;
        VARIANT value{};
        int result=0;
        if(SUCCEEDED(item->GetCachedPropertyValue(id,&value))&&value.vt==VT_I4)
            result=value.lVal;
        VariantClear(&value);
        return result;
    }
    bool read(HWND window,int total){
        clear();
        if(!window||total<=0||!initialize())return false;
        Ref<IUIAutomationElement> root;
        Ref<IUIAutomationElementArray> rows;
        if(FAILED(ui->ElementFromHandle(window,&root.p))||!root.p||
           FAILED(root->FindAllBuildCache(TreeScope_Descendants,listItems.p,request.p,&rows.p))||
           !rows.p)return false;
        int n=0;
        // Only matching rows cross into this process. Still validate each
        // cached flag because the list may move during a scroll.
        if(FAILED(rows->get_Length(&n))||n<=0||n>32768)return false;
        auto order=static_cast<int*>(CoTaskMemAlloc(size_t(n)*sizeof(int)));
        if(!order)return false;
        bool valid=true;
        for(int i=0;i<n&&valid;++i){
            Ref<IUIAutomationElement> row;
            BOOL off=TRUE;
            if(FAILED(rows->GetElement(i,&row.p))||!row.p||FAILED(row->get_CachedIsOffscreen(&off))){
                valid=false;
                break;
            }
            if(off)continue;
            int one=number(row.p,index);
            if(one<=0)one=number(row.p,UIA_PositionInSetPropertyId);
            if(one<=0||one>total){valid=false;break;}
            order[length++]=one-1;
        }
        if(!valid||!length){
            CoTaskMemFree(order);
            length=0;
            return false;
        }
        indexes=order;
        return true;
    }
};
}
