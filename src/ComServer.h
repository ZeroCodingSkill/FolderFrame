#pragma once
// A single-translation-unit COM server. Each DLL counts its own objects.
#include <windows.h>
#ifdef FF_FREESTANDING
inline void* operator new(size_t,void* p) noexcept {return p;}
extern "C" void __cxa_pure_virtual(){__builtin_trap();}
extern "C" const IID IID_IUnknown={0,0,0,{0xc0,0,0,0,0,0,0,0x46}};
#else
#include <new>
#endif

namespace ff {
static volatile LONG instances=0;
template<class T> struct Counted {
    volatile LONG refs=1;
    Counted(){InterlockedIncrement(&instances);}
    ~Counted(){InterlockedDecrement(&instances);}
    static T* make(){
        void* p=HeapAlloc(GetProcessHeap(),HEAP_ZERO_MEMORY,sizeof(T));
        return p?new(p) T():nullptr;
    }
    ULONG retain(){return InterlockedIncrement(&refs);}
    ULONG release(){
        auto n=InterlockedDecrement(&refs);
        if(n==0){
            auto p=static_cast<T*>(this);
            p->~T();
            HeapFree(GetProcessHeap(),0,p);
        }
        return n;
    }
};
#define REF_METHODS \
 ULONG STDMETHODCALLTYPE AddRef() override {return retain();} \
 ULONG STDMETHODCALLTYPE Release() override {return release();}
#define HR HRESULT STDMETHODCALLTYPE
#define QI_END if(!*out)return E_NOINTERFACE; AddRef();return S_OK;

template<class Product>
class Factory final:public IClassFactory,public Counted<Factory<Product>>{
    using Counted<Factory<Product>>::retain;
    using Counted<Factory<Product>>::release;
public:
    REF_METHODS
    HR QueryInterface(REFIID i,void** out) override{
        if(!out)return E_POINTER;
        *out=nullptr;
        if(i==IID_IUnknown||i==IID_IClassFactory)*out=static_cast<IClassFactory*>(this);
        QI_END
    }
    HR CreateInstance(IUnknown* parent,REFIID i,void** out) override{
        if(!out)return E_POINTER;
        *out=nullptr;
        if(parent)return CLASS_E_NOAGGREGATION;
        auto instance=Product::make();
        if(!instance)return E_OUTOFMEMORY;
        auto hr=instance->QueryInterface(i,out);
        instance->Release();
        return hr;
    }
    HR LockServer(BOOL enable) override{
        if(enable)InterlockedIncrement(&instances);else InterlockedDecrement(&instances);
        return S_OK;
    }
};
template<class Product> HRESULT CreateFactory(REFIID iid,void** out){
    auto factory=Factory<Product>::make();
    if(!factory)return E_OUTOFMEMORY;
    auto hr=factory->QueryInterface(iid,out);
    factory->Release();
    return hr;
}
inline bool IsIdle(){
    return !InterlockedCompareExchange(&instances,0,0);
}
}
