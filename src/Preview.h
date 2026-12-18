#pragma once
// Direct-folder preview for desktop Windows. Images are decoded by WIC.
// Only an individual file may request a real shell content thumbnail.
#ifndef NOMINMAX
#define NOMINMAX
#endif
#include <windows.h>
#include <wincodec.h>
#include <strsafe.h>
#include <shlobj.h>
#include <thumbcache.h>
#include "MediaFormats.h"


namespace ff {
template<typename T> struct Ref {
    T *p=nullptr;
    Ref()=default;
    ~Ref(){ if(p) p->Release(); }
    Ref(const Ref&)=delete;
    Ref& operator=(const Ref&)=delete;
    T* operator->() const { return p; }
};

constexpr DWORD skip = FILE_ATTRIBUTE_SYSTEM | FILE_ATTRIBUTE_HIDDEN |
    FILE_ATTRIBUTE_OFFLINE | FILE_ATTRIBUTE_REPARSE_POINT | 0x40000u | 0x400000u;
constexpr unsigned cap = 12;
constexpr unsigned mediaRank = 20;
constexpr unsigned mediaCap = 4;
// One additional fallback is allowed only when the first four non-text
// choices are all videos or all documents, and none returned an image.
constexpr unsigned candidateCapacity=cap+mediaCap+1;
// The shell chooses a cache tier, which can exceed the requested icon size.
// cx is an upper bound. A 1024-square 32-bit destination uses at most 4 MiB.
// Never allocate based on an arbitrary large cx from a caller.
constexpr UINT minimumPreviewSide=16;
constexpr UINT maximumRenderSide=1024;
constexpr LONG maximumStoredSide=4096;
// The renderer and the cache inspector must round in exactly the same
// direction. All inputs are nonnegative bounded artwork coordinates.
namespace artwork {
constexpr UINT reference=256,coverWidth=208,coverHeight=137,centerY=134;
constexpr int scale(UINT side,UINT value){
    return int((side*value+reference/2)/reference);
}
constexpr int left(UINT side,int width){return (int(side)-width)/2;}
constexpr int top(UINT side,int height){return scale(side,centerY)-height/2;}
constexpr bool inside(UINT side){
    const int w=scale(side,coverWidth),h=scale(side,coverHeight);
    const int x=left(side,w),y=top(side,h);
    return w>0&&h>0&&x>0&&y>0&&x+w<int(side)&&y+h<int(side);
}
// Keep evaluation in small blocks for compilers with a low constexpr limit.
template<UINT First,UINT Last,bool (*Check)(UINT)>
constexpr bool everySize(){
    if constexpr(Last-First>63){
        constexpr auto middle=(First+Last)/2;
        constexpr bool lower=everySize<First,middle,Check>();
        constexpr bool upper=everySize<middle+1,Last,Check>();
        return lower&&upper;
    }else{
        for(UINT side=First;side<=Last;++side)if(!Check(side))return false;
        return true;
    }
}
static_assert(everySize<minimumPreviewSide,maximumRenderSide,inside>(),
              "The cover must leave a transparent perimeter at every render size");
}
inline UINT RenderSide(UINT requested){
    return requested>maximumRenderSide?maximumRenderSide:requested;
}
struct Choice {
    wchar_t name[MAX_PATH];
    FILETIME time;
    unsigned short rank;
    Format format;
    void assign(const WIN32_FIND_DATAW& file,unsigned score,Format type){
        StringCchCopyW(name,MAX_PATH,file.cFileName);
        time=file.ftLastWriteTime;
        rank=static_cast<unsigned short>(score);
        format=type;
    }
};
static_assert(sizeof(Choice)==532,"Keep the candidate record within the x64 preview budget");
struct Options {
    bool preferNewest=true;
    bool pixel=true;
    bool crop=false;
    bool honorCustom=true;
};
inline bool Equal(const wchar_t* a, const wchar_t* b) {
    return CompareStringOrdinal(a,-1,b,-1,TRUE)==CSTR_EQUAL;
}
template<size_t N>
inline bool NameEquals(PCWSTR name,size_t length,const wchar_t (&stem)[N]){
    return length==N-1&&CompareStringOrdinal(name,int(length),stem,int(length),TRUE)==CSTR_EQUAL;
}
inline unsigned Score(PCWSTR name,PCWSTR dot,Format type){
    if(!PhotoFormat(type))return type==Format::Note?mediaRank+1:mediaRank;
    const size_t length=size_t(dot-name);
    if(NameEquals(name,length,L"cover"))return 0;
    if(NameEquals(name,length,L"folder"))return 1;
    if(NameEquals(name,length,L"front"))return 2;
    if(NameEquals(name,length,L"poster"))return 3;
    if(NameEquals(name,length,L"thumbnail"))return 4;
    return type==Format::Raw?11:10;
}
inline bool Earlier(const WIN32_FIND_DATAW& file,unsigned score,const Choice& other,bool newest){
    if(score!=other.rank)return score<other.rank;
    if(newest){
        LONG diff=CompareFileTime(&file.ftLastWriteTime,&other.time);
        if(diff)return diff>0;
    }
    return CompareStringOrdinal(file.cFileName,-1,other.name,-1,TRUE)==CSTR_LESS_THAN;
}
inline UINT VolumeKind(PCWSTR path){
    wchar_t drive[]={path[0],L':',L'\\',0};
    return GetDriveTypeW(drive);
}
inline bool LocalVolume(UINT kind,bool removable){
    return kind==DRIVE_FIXED||kind==DRIVE_RAMDISK||
           (removable&&(kind==DRIVE_REMOVABLE||kind==DRIVE_CDROM));
}
// After checking the drive type, check every path component. No positive
// path or volume result is retained across requests or drive changes.
inline bool LocalDirectoryPath(const wchar_t* path) {
    if(!path || !path[0] || path[1]!=L':' || path[2]!=L'\\' || !path[3] ||
       lstrlenW(path)>=MAX_PATH-4 || wcspbrk(path+3,L"*?:\"<>|/")) return false;
    wchar_t check[MAX_PATH];
    if(FAILED(StringCchCopyW(check,MAX_PATH,path)))return false;
    // Do not follow a junction inside an otherwise local path.
    for(wchar_t* p=check+3;;++p){
        if(*p && *p!=L'\\') continue;
        if(p[-1]==L'\\'||p[-1]==L'.'||p[-1]==L' ')return false;
        wchar_t hold=*p;
        *p=0;
        DWORD a=GetFileAttributesW(check);
        *p=hold;
        if(a==INVALID_FILE_ATTRIBUTES || !(a&FILE_ATTRIBUTE_DIRECTORY) ||
           (a & (FILE_ATTRIBUTE_REPARSE_POINT | FILE_ATTRIBUTE_OFFLINE | 0x40000u | 0x400000u)))return false;
        if(!hold) return (a&(FILE_ATTRIBUTE_HIDDEN|FILE_ATTRIBUTE_SYSTEM))==0;
    }
}
inline bool LocalFolder(PCWSTR path){
    return path&&path[0]&&path[1]==L':'&&path[2]==L'\\'&&path[3]&&
           LocalVolume(VolumeKind(path),true)&&LocalDirectoryPath(path);
}
inline bool Join(wchar_t* full,const wchar_t* path,const wchar_t* child){
    return SUCCEEDED(StringCchPrintfW(full,MAX_PATH,L"%ls\\%ls",path,child));
}
inline bool HasCustomIcon(PCWSTR dir){
    wchar_t path[MAX_PATH]{};
    if(!Join(path,dir,L"desktop.ini"))return true;
    auto a=GetFileAttributesW(path);
    if(a==INVALID_FILE_ATTRIBUTES)return GetLastError()!=ERROR_FILE_NOT_FOUND;
    if(a&(FILE_ATTRIBUTE_DIRECTORY|FILE_ATTRIBUTE_REPARSE_POINT|FILE_ATTRIBUTE_OFFLINE|0x40000u|0x400000u))return true;
    wchar_t v[8]{};
    return GetPrivateProfileStringW(L".ShellClassInfo",L"IconResource",L"",v,8,path)||
           GetPrivateProfileStringW(L".ShellClassInfo",L"IconFile",L"",v,8,path);
}
constexpr DWORD maxPictureBytes=64*1024*1024;
template<class Entry>
inline bool PhotoSize(Format type,const Entry& data){
    if(data.nFileSizeHigh||!data.nFileSizeLow)return false;
    return data.nFileSizeLow<=maxPictureBytes||
        (data.nFileSizeLow<=512*1024*1024&&type==Format::Raw);
}
// Keep names in fixed slots. Moving a candidate moves only a pointer. Two
// local slots cover small folders without a heap allocation for ranking.
struct Candidates {
    static constexpr unsigned localCapacity=2;
    static_assert(localCapacity<mediaCap&&localCapacity<cap);
    struct Overflow {
        Choice slots[cap+mediaCap-localCapacity];
        Choice bestByKind[2];
    };
    Choice local[localCapacity];
    Overflow* extra=nullptr;
    unsigned reserved=0;
    Choice* order[candidateCapacity];
    Candidates()=default;
    Candidates(const Candidates&)=delete;
    ~Candidates(){if(extra)CoTaskMemFree(extra);}
    bool expand(unsigned media){
        extra=static_cast<Overflow*>(CoTaskMemAlloc(sizeof(Overflow)));
        if(!extra)return false;
        // At most two earlier entries exist, in rank order. Save the first
        // of each media kind before a later entry can reuse its slot.
        extra->bestByKind[0].name[0]=extra->bestByKind[1].name[0]=0;
        for(unsigned i=0;i<media;++i){
            const auto& entry=*order[cap+i];
            if(entry.rank!=mediaRank)continue;
            auto& best=extra->bestByKind[entry.format==Format::Video?1:0];
            if(!best.name[0])best=entry;
        }
        return true;
    }
    void insert(unsigned offset,unsigned limit,unsigned& used,const WIN32_FIND_DATAW& item,
                unsigned score,Format type,bool newest){
        auto entries=order+offset;
        unsigned lo=0,hi=used;
        if(used==limit){
            if(!Earlier(item,score,*entries[used-1],newest))return;
            --hi;
        }
        // As before, put ties after all existing equal entries.
        while(lo<hi){
            unsigned mid=(lo+hi)/2;
            if(Earlier(item,score,*entries[mid],newest))hi=mid;
            else lo=mid+1;
        }
        Choice* destination;
        if(used==limit)destination=entries[used-1];
        else{
            unsigned index=reserved++;
            destination=index<localCapacity?local+index:extra->slots+(index-localCapacity);
            ++used;
        }
        destination->assign(item,score,type);
        for(unsigned j=used-1;j>lo;--j)entries[j]=entries[j-1];
        entries[lo]=destination;
    }
    unsigned read(const wchar_t* dir,const Options& opt){
        if(!LocalFolder(dir)||(opt.honorCustom&&HasCustomIcon(dir)))return 0;
        wchar_t pattern[MAX_PATH];
        if(!Join(pattern,dir,L"*"))return 0;
        WIN32_FIND_DATAW item{};
        HANDLE search=FindFirstFileExW(pattern,FindExInfoBasic,&item,FindExSearchNameMatch,nullptr,FIND_FIRST_EX_LARGE_FETCH);
        if(search==INVALID_HANDLE_VALUE)return 0;
        unsigned n=0,media=0;
        ULONGLONG start=GetTickCount64();
        unsigned checked=0;
        do{
            if((++checked%64==0&&GetTickCount64()-start>60)||checked>8192)break;
            if(item.dwFileAttributes&(skip|FILE_ATTRIBUTE_DIRECTORY))continue;
            if(!item.nFileSizeHigh&&!item.nFileSizeLow)continue;
            auto dot=wcsrchr(item.cFileName,L'.');
            if(!dot||dot==item.cFileName)continue;
            const Format type=FormatOf(dot);
            if(type==Format::None)continue;
            if(PhotoFormat(type)&&!PhotoSize(type,item))continue;
            // Smallest possible nonempty ZIP package with one entry.
            if(type==Format::Package&&!item.nFileSizeHigh&&item.nFileSizeLow<30+46+22)continue;
            if(reserved>=localCapacity&&!extra&&!expand(media)){
                FindClose(search);
                return 0;
            }
            unsigned score=Score(item.cFileName,dot,type);
            if(extra&&score==mediaRank){
                auto& best=extra->bestByKind[type==Format::Video?1:0];
                if(!best.name[0]||Earlier(item,score,best,opt.preferNewest))best.assign(item,score,type);
            }
            if(score<mediaRank)insert(0,cap,n,item,score,type,opt.preferNewest);
            else insert(cap,mediaCap,media,item,score,type,opt.preferNewest);
        }while(FindNextFileW(search,&item));
        FindClose(search);
        if(media==mediaCap&&extra&&extra->bestByKind[0].name[0]&&extra->bestByKind[1].name[0]){
            // A fifth attempt rescues the other kind only when the first
            // four are homogeneous. Notes cannot displace a document.
            unsigned kinds=0;
            for(unsigned i=0;i<media;++i)kinds|=order[cap+i]->format==Format::Video?2u:1u;
            if(kinds!=3){
                order[cap+media]=&extra->bestByKind[kinds==1?1:0];
                ++media;
            }
        }
        if(media&&n<cap)MoveMemory(order+n,order+cap,media*sizeof(*order));
        return n+media;
    }
};
inline WICBitmapTransformOptions Orientation(IWICBitmapFrameDecode* frame) {
    Ref<IWICMetadataQueryReader> reader;
    if(!frame||FAILED(frame->GetMetadataQueryReader(&reader.p))||!reader.p)return WICBitmapTransformRotate0;
    static constexpr PCWSTR queries[]={
        L"/app1/ifd/{ushort=274}",L"/ifd/{ushort=274}",
        L"/eXIf/ifd/{ushort=274}",L"/exif/ifd/{ushort=274}"
    };
    UINT tag=1;
    for(auto query:queries){
        PROPVARIANT val{};
        bool valid=SUCCEEDED(reader->GetMetadataByName(query,&val))&&
                   val.vt==VT_UI2&&val.uiVal>=1&&val.uiVal<=8;
        if(valid)tag=val.uiVal;
        PropVariantClear(&val);
        if(valid)break;
    }
    switch(tag){
        case 2:return WICBitmapTransformFlipHorizontal;
        case 3:return WICBitmapTransformRotate180;
        case 4:return WICBitmapTransformFlipVertical;
        case 5:return (WICBitmapTransformOptions)(WICBitmapTransformRotate90|WICBitmapTransformFlipHorizontal);
        case 6:return WICBitmapTransformRotate90;
        case 7:return (WICBitmapTransformOptions)(WICBitmapTransformRotate270|WICBitmapTransformFlipHorizontal);
        case 8:return WICBitmapTransformRotate270;
        default:return WICBitmapTransformRotate0;
    }
}
struct Surface {
    UINT side;
    DWORD* bits=nullptr;
    HBITMAP bitmap=nullptr;
    explicit Surface(UINT sz):side(sz) {
        BITMAPINFO info{};
        info.bmiHeader.biSize=sizeof(BITMAPINFOHEADER);
        info.bmiHeader.biWidth=LONG(side);
        info.bmiHeader.biHeight=-LONG(side);
        info.bmiHeader.biPlanes=1;
        info.bmiHeader.biBitCount=32;
        bitmap=CreateDIBSection(nullptr,&info,DIB_RGB_COLORS,(void**)&bits,nullptr,0);
        if(bits) ZeroMemory(bits,side*side*4);
    }
    Surface(const Surface&)=delete;
    ~Surface(){if(bitmap)DeleteObject(bitmap);}
    HBITMAP take(){
        // The cover and folder stop short of the canvas edge. Tiny stock
        // icons on some themes can otherwise leave a one-pixel fringe.
        if(bits&&side>=minimumPreviewSide){
            for(UINT i=0;i<side;++i){
                bits[i]=bits[(side-1)*side+i]=0;
                bits[i*side]=bits[i*side+side-1]=0;
            }
        }
        HBITMAP out=bitmap;bitmap=nullptr;return out;
    }
    int unit(UINT val)const{return artwork::scale(side,val);}
    bool drawIcon(PCWSTR module,int index){
        HICON icon=nullptr;
        UINT group=0;
        PrivateExtractIconsW(module,index,int(side),int(side),&icon,&group,1,0);
        if(icon) {
            HDC dc=CreateCompatibleDC(nullptr);
            bool drawn=false;
            if(dc){
                auto old=SelectObject(dc,bitmap);
                if(old)drawn=DrawIconEx(dc,0,0,icon,int(side),int(side),0,nullptr,DI_NORMAL)!=FALSE;
                SelectObject(dc,old);
                DeleteDC(dc);
                GdiFlush();
            }
            DestroyIcon(icon);
            // Reject an opaque square from a replacement icon resource and
            // let the caller use the simple transparent folder fallback.
            if(drawn&&!(bits[0]>>24)&&!(bits[side-1]>>24)&&
               !(bits[(side-1)*side]>>24)&&!(bits[side*side-1]>>24))return true;
            if(drawn)ZeroMemory(bits,side*side*4);
        }
        return false;
    }
    void back(){
        // Only the rear artwork is read from the user's Windows installation.
        wchar_t module[MAX_PATH]{};
        const UINT length=GetSystemDirectoryW(module,ARRAYSIZE(module));
        if(length&&length<ARRAYSIZE(module)&&SUCCEEDED(StringCchCatW(module,MAX_PATH,L"\\imageres.dll"))&&
           drawIcon(module,-5)){
            auto tab=bits[unit(52)*side+unit(46)];
            if((tab>>24)>128 && ((tab>>16)&255)>165)return;
            ZeroMemory(bits,side*side*4);
        }
        // Even when the Windows artwork is unavailable, scale the six
        // fixed coordinates just once. Only the right edge changes by row.
        const int left=unit(12),right=unit(244),top=unit(32),bottom=unit(216);
        const int tab=unit(95),split=unit(57);
        for(int y=top;y<bottom;++y){
            const int end=tab+y-top+1;
            const int limit=y<split&&end<right?end:right;
            DWORD* row=bits+side*UINT(y);
            for(int x=left;x<limit;++x)row[x]=0xFFFFC031;
        }
    }
};
enum class CoverFailure { Unavailable, FileSize, Dimensions, JpegThumbnail };
enum class FramePath { Reject, Direct, EmbeddedOnly };
constexpr FramePath FramePolicy(UINT w,UINT h){
    if(!w||!h||w>50000||h>50000)return FramePath::Reject;
    return UINT64(w)*h<=64000000?FramePath::Direct:FramePath::EmbeddedOnly;
}
static_assert(FramePolicy(8000,8000)==FramePath::Direct &&
              FramePolicy(8001,8000)==FramePath::EmbeddedOnly &&
              FramePolicy(50000,50000)==FramePath::EmbeddedOnly &&
              FramePolicy(50001,1)==FramePath::Reject && FramePolicy(0,1)==FramePath::Reject);

// Only read a JPEG's existing thumbnail. Never ask the shell or a scaler
// to make one from the full frame. Cache an oriented, independent bitmap
// so the directory provider can close the decoder before GetThumbnail.
inline bool EmbeddedJpeg(IWICImagingFactory* factory,IWICBitmapDecoder* decoder,
                         IWICBitmapFrameDecode* frame,Ref<IWICBitmap>& content){
    Ref<IWICBitmapSource> local,global;
    IWICBitmapSource* source=nullptr;
    if(frame->GetThumbnail(&local.p)==S_OK&&local.p)source=local.p;
    else if(decoder->GetThumbnail(&global.p)==S_OK&&global.p)source=global.p;
    UINT w=0,h=0;
    if(!source||FAILED(source->GetSize(&w,&h))||!w||!h||w>1024||h>1024)return false;
    Ref<IWICFormatConverter> pixels;
    if(FAILED(factory->CreateFormatConverter(&pixels.p))||!pixels.p||
       FAILED(pixels->Initialize(source,GUID_WICPixelFormat32bppPBGRA,WICBitmapDitherTypeNone,
                                 nullptr,0,WICBitmapPaletteTypeCustom)))return false;
    source=pixels.p;
    Ref<IWICBitmapFlipRotator> rotated;
    const auto transform=Orientation(frame);
    if(transform!=WICBitmapTransformRotate0){
        if(FAILED(factory->CreateBitmapFlipRotator(&rotated.p))||!rotated.p||
           FAILED(rotated->Initialize(source,transform)))return false;
        source=rotated.p;
    }
    Ref<IWICBitmap> copy;
    if(FAILED(factory->CreateBitmapFromSource(source,WICBitmapCacheOnLoad,&copy.p))||!copy.p)return false;
    content.p=copy.p;
    copy.p=nullptr;
    return true;
}
// Both inputs are premultiplied BGRA. The folder artwork itself supplies
// the background. Never erase genuine white pixels in a source image.
inline DWORD Over(DWORD front,DWORD back){
    unsigned alpha=front>>24;
    if(!alpha)return back;
    if(alpha==255)return front;
    DWORD pixel=0;
    for(int shift=0;shift<=24;shift+=8){
        DWORD channel=((front>>shift)&255)+(((back>>shift)&255)*(255-alpha)+127)/255;
        pixel|=(channel>255?255:channel)<<shift;
    }
    return pixel;
}
// Only layouts with no alpha channel qualify. Indexed images may have a
// transparent palette entry, and an unknown layout always needs blending.
inline bool OpaqueLayout(IWICBitmapSource* source){
    WICPixelFormatGUID fmt{};
    if(FAILED(source->GetPixelFormat(&fmt)))return false;
    return IsEqualGUID(fmt,GUID_WICPixelFormat24bppBGR)||
           IsEqualGUID(fmt,GUID_WICPixelFormat24bppRGB)||
           IsEqualGUID(fmt,GUID_WICPixelFormat32bppBGR)||
           IsEqualGUID(fmt,GUID_WICPixelFormat8bppGray)||
           IsEqualGUID(fmt,GUID_WICPixelFormat16bppGray);
}
inline HBITMAP Compose(IWICImagingFactory* factory,IWICBitmapSource* source,UINT side,const Options& opt,
                       WICBitmapTransformOptions transform=WICBitmapTransformRotate0){
    UINT width=0,height=0;
    if(!source||FAILED(source->GetSize(&width,&height))||!width||!height)return nullptr;
    Surface result(side);
    if(!result.bitmap || !result.bits)return nullptr;
    // Scale before rotating to avoid rescanning an entire TIFF or JPEG
    // once per column. Swap the fit box for a quarter turn.
    unsigned turn=unsigned(transform)&3;
    int maxw=result.unit((turn&1)?artwork::coverHeight:artwork::coverWidth);
    int maxh=result.unit((turn&1)?artwork::coverWidth:artwork::coverHeight);
    Ref<IWICBitmapClipper> crop;
    int w=int(width),h=int(height);
    if(opt.crop){
        int cw=w,ch=h;
        if(w*maxh>h*maxw)cw=MulDiv(h,maxw,maxh);else ch=MulDiv(w,maxh,maxw);
        if(cw<1)cw=1;
        if(ch<1)ch=1;
        WICRect rect={(w-cw)/2,(h-ch)/2,cw,ch};
        if(FAILED(factory->CreateBitmapClipper(&crop.p))||!crop.p||FAILED(crop->Initialize(source,&rect)))return nullptr;
        source=crop.p;w=cw;h=ch;
    }
    int dw=maxw,dh=maxh;
    if(w*maxh>h*maxw) dh=MulDiv(h,maxw,w);else dw=MulDiv(w,maxh,h);
    if(dw<1)dw=1;
    if(dh<1)dh=1;
    Ref<IWICBitmapScaler> scaled;
    bool nearest=opt.pixel&&width<=128&&height<=128;
    auto mode=nearest ? WICBitmapInterpolationModeNearestNeighbor : WICBitmapInterpolationModeFant;
    if(FAILED(factory->CreateBitmapScaler(&scaled.p))||!scaled.p||FAILED(scaled->Initialize(source,UINT(dw),UINT(dh),mode)))return nullptr;
    Ref<IWICFormatConverter> converted;
    if(FAILED(factory->CreateFormatConverter(&converted.p))||!converted.p||
       FAILED(converted->Initialize(scaled.p,GUID_WICPixelFormat32bppPBGRA,WICBitmapDitherTypeNone,nullptr,0,WICBitmapPaletteTypeCustom)))return nullptr;
    result.back();
    int visibleWidth=(turn&1)?dh:dw,visibleHeight=(turn&1)?dw:dh;
    int x0=artwork::left(side,visibleWidth),y0=artwork::top(side,visibleHeight);
    if(x0<0||y0<0||x0+visibleWidth>int(side)||y0+visibleHeight>int(side))return nullptr;
    // CopyPixels writes only the image width on each row. Keep the stride
    // of the folder DIB so an upright opaque photo lands directly in place.
    if(transform==WICBitmapTransformRotate0&&OpaqueLayout(source)){
        const UINT offset=UINT(y0)*side+UINT(x0);
        const UINT stride=side*sizeof(DWORD);
        const UINT available=(side*side-offset)*sizeof(DWORD);
        if(converted->CopyPixels(nullptr,stride,available,
                                 reinterpret_cast<BYTE*>(result.bits+offset))==S_OK)
            return result.take();
        // A codec can reject padded rows after a partial write. Restore the
        // artwork before retrying with a tightly packed intermediate image.
        ZeroMemory(result.bits,side*side*sizeof(DWORD));
        result.back();
    }
    UINT bytes=UINT(dw*dh*4);
    auto pixels=static_cast<DWORD*>(CoTaskMemAlloc(bytes));
    if(!pixels)return nullptr;
    HRESULT hr=converted->CopyPixels(nullptr,UINT(dw*4),bytes,reinterpret_cast<BYTE*>(pixels));
    if(SUCCEEDED(hr))for(int y=0;y<dh;++y){
        if(transform==WICBitmapTransformRotate0){
            auto dst=result.bits+(y0+y)*side+x0;
            for(int x=0;x<dw;++x)dst[x]=Over(pixels[y*dw+x],dst[x]);
            continue;
        }
        for(int x=0;x<dw;++x){
            int dx=x,dy=y;
            if(turn==1){dx=dh-1-y;dy=x;}
            if(turn==2){dx=dw-1-x;dy=dh-1-y;}
            if(turn==3){dx=y;dy=dw-1-x;}
            if(transform&WICBitmapTransformFlipHorizontal)dx=visibleWidth-1-dx;
            if(transform&WICBitmapTransformFlipVertical)dy=visibleHeight-1-dy;
            auto& dst=result.bits[(y0+dy)*side+x0+dx];
            dst=Over(pixels[y*dw+x],dst);
        }
    }
    CoTaskMemFree(pixels);
    if(FAILED(hr))return nullptr;
    return result.take();
}
// A text source file and a transport stream can both end in .ts. Avoid
// repeated, slow codec requests for plain text in a programming project.
// Also skip a second, shell-based lookup for a broken HEIF/WebP header.
inline bool ContentHeader(PCWSTR path,PCWSTR ext,Format type){
    if(!ext)return false;
    bool transport=type==Format::Video&&Equal(ext,L".ts");
    if(!transport&&type!=Format::Modern&&type!=Format::Raw)return true;
    auto h=CreateFileW(path,GENERIC_READ,FILE_SHARE_READ|FILE_SHARE_WRITE|FILE_SHARE_DELETE,
                       nullptr,OPEN_EXISTING,FILE_FLAG_OPEN_REPARSE_POINT,nullptr);
    if(h==INVALID_HANDLE_VALUE)return false;
    BYTE bytes[512]{};
    DWORD n=0;
    bool ok=ReadFile(h,bytes,transport?512:16,&n,nullptr)!=FALSE;
    CloseHandle(h);
    if(!ok||n<12)return false;
    if(transport){
        if((bytes[0]==0x47&&n>188&&bytes[188]==0x47)||
           (bytes[4]==0x47&&n>196&&bytes[196]==0x47)||!memcmp(bytes,"ID3",3))return true;
        for(DWORD i=0;i<n;++i)
            if(bytes[i]<32&&bytes[i]!=9&&bytes[i]!=10&&bytes[i]!=12&&bytes[i]!=13)return true;
        return false;
    }
    if(Equal(ext,L".webp"))return !memcmp(bytes,"RIFF",4)&&!memcmp(bytes+8,"WEBP",4);
    if(Equal(ext,L".apng"))return !memcmp(bytes,"\x89PNG\r\n\x1a\n",8);
    if(type==Format::Raw&&!Equal(ext,L".cr3"))
        return !memcmp(bytes,"II\x2a\0",4)||!memcmp(bytes,"MM\0\x2a",4);
    return !memcmp(bytes+4,"ftyp",4);
}
inline bool FileThumbnail(IWICImagingFactory* factory,PCWSTR path,Format type,Ref<IWICBitmap>& result){
    WIN32_FILE_ATTRIBUTE_DATA data{};
    if(!GetFileAttributesExW(path,GetFileExInfoStandard,&data)||
       (data.dwFileAttributes&(skip|FILE_ATTRIBUTE_DIRECTORY))||
       (!data.nFileSizeHigh&&!data.nFileSizeLow))return false;
    // Check only a candidate that would otherwise be sent to a document
    // handler. A normal package starts with PK, an encrypted Office file
    // can use a compound-file envelope. Never walk the archive contents.
    auto ext=wcsrchr(path,L'.');
    if((PhotoFormat(type)&&!PhotoSize(type,data))||!ContentHeader(path,ext,type))return false;
    if(type==Format::Package){
        auto h=CreateFileW(path,GENERIC_READ,FILE_SHARE_READ|FILE_SHARE_WRITE|FILE_SHARE_DELETE,
                           nullptr,OPEN_EXISTING,FILE_FLAG_OPEN_REPARSE_POINT,nullptr);
        if(h==INVALID_HANDLE_VALUE)return false;
        DWORD sig=0,bytes=0;
        bool read=ReadFile(h,&sig,sizeof(sig),&bytes,nullptr)&&bytes==sizeof(sig);
        CloseHandle(h);
        if(!read||((sig&0xffff)!=0x4b50&&sig!=0xe011cfd0))return false;
    }
    Ref<IShellItem> file;
    Ref<IThumbnailCache> cache;
    Ref<ISharedBitmap> thumbnail;
    SFGAOF mask=SFGAO_FILESYSTEM|SFGAO_FOLDER|SFGAO_LINK|SFGAO_HIDDEN|SFGAO_SYSTEM,attrs=0;
    if(FAILED(SHCreateItemFromParsingName(path,nullptr,IID_PPV_ARGS(&file.p)))||!file.p||
       FAILED(file->GetAttributes(mask,&attrs))||(attrs&mask)!=SFGAO_FILESYSTEM||
       FAILED(CoCreateInstance(CLSID_LocalThumbnailCache,nullptr,CLSCTX_INPROC_SERVER,IID_PPV_ARGS(&cache.p)))||!cache.p)return false;
    // Request content thumbnails only. Do not substitute a file-type icon
    // or put an intermediate lossy copy of the file in the Windows cache.
    auto hr=cache->GetThumbnail(file.p,512,WTS_EXTRACTDONOTCACHE,&thumbnail.p,nullptr,nullptr);
    if(FAILED(hr)||!thumbnail.p)return false;
    HBITMAP bits=nullptr;
    WTS_ALPHATYPE alpha=WTSAT_UNKNOWN;
    if(FAILED(thumbnail->GetSharedBitmap(&bits))||!bits)return false;
    thumbnail->GetFormat(&alpha);
    BITMAP description{};
    // ISharedBitmap owns the handle. WIC makes its own copy of the pixels.
    return GetObjectW(bits,sizeof(description),&description)&&
            description.bmWidth>0&&description.bmWidth<=2048&&
            description.bmHeight>0&&description.bmHeight<=2048&&
            SUCCEEDED(factory->CreateBitmapFromHBITMAP(bits,nullptr,
                alpha==WTSAT_ARGB&&description.bmBitsPixel==32?
                WICBitmapUsePremultipliedAlpha:WICBitmapIgnoreAlpha,&result.p))&&result.p;
}
// Keep both paths identical. During provider initialization, ordinary WIC
// files need a metadata check only. Reuse a real shell thumbnail once.
// Cameras use Windows' reduced preview only, including large RAW captures.
inline bool CoverSource(IWICImagingFactory* factory,PCWSTR path,Format type,
                        Ref<IWICBitmapDecoder>& decoder,Ref<IWICBitmapFrameDecode>& frame,
                        Ref<IWICBitmap>& content,CoverFailure* failure=nullptr){
    if(!factory||type==Format::None)return false;
    // Never fall through to a full camera sensor decode inside Explorer.
    if(!PhotoFormat(type)||type==Format::Raw)return FileThumbnail(factory,path,type,content);
    // A manual cover bypasses directory enumeration. Always recheck the file.
    WIN32_FILE_ATTRIBUTE_DATA data{};
    if(!GetFileAttributesExW(path,GetFileExInfoStandard,&data)||
       (data.dwFileAttributes&(skip|FILE_ATTRIBUTE_DIRECTORY)))return false;
    if(data.nFileSizeHigh||data.nFileSizeLow>maxPictureBytes){
        if(failure)*failure=CoverFailure::FileSize;
        return false;
    }
    if(!data.nFileSizeLow)return false;
    if(FAILED(factory->CreateDecoderFromFilename(path,&GUID_VendorMicrosoft,GENERIC_READ,
              WICDecodeMetadataCacheOnDemand,&decoder.p))||!decoder.p||
       FAILED(decoder->GetFrame(0,&frame.p))||!frame.p){
        // Only a missing decoder can fall back to a modern-format shell provider.
        return !frame.p&&type==Format::Modern&&FileThumbnail(factory,path,type,content);
    }
    UINT width=0,height=0;
    if(FAILED(frame->GetSize(&width,&height)))return false;
    const auto policy=FramePolicy(width,height);
    if(policy==FramePath::Direct)return true;
    GUID container{};
    if(policy==FramePath::EmbeddedOnly&&type==Format::Photo&&
       SUCCEEDED(decoder->GetContainerFormat(&container))&&IsEqualGUID(container,GUID_ContainerFormatJpeg)){
        if(EmbeddedJpeg(factory,decoder.p,frame.p,content))return true;
        if(failure)*failure=CoverFailure::JpegThumbnail;
        return false;
    }
    if(failure)*failure=CoverFailure::Dimensions;
    return false;
}
inline HBITMAP Image(IWICImagingFactory* factory,const wchar_t* path,UINT side,const Options& opt,Format type,
                     CoverFailure* failure=nullptr){
    Ref<IWICBitmapDecoder> decoder;
    Ref<IWICBitmapFrameDecode> frame;
    Ref<IWICBitmap> content;
    if(!CoverSource(factory,path,type,decoder,frame,content,failure))return nullptr;
    if(content.p)return Compose(factory,content.p,side,opt);
    if(!frame.p)return nullptr;
    return Compose(factory,frame.p,side,opt,Orientation(frame.p));
}
// Share the same candidate order, filtering and retry limits between the
// item-initialization check and actual rendering. A choice never owns a file.
template<class Accept>
inline bool TryImages(PCWSTR dir,const Options& opt,Accept accept){
    Candidates items;
    unsigned n=items.read(dir,opt);
    if(!n)return false;
    Ref<IWICImagingFactory> factory;
    if(FAILED(CoCreateInstance(CLSID_WICImagingFactory,nullptr,CLSCTX_INPROC_SERVER,IID_PPV_ARGS(&factory.p))))return false;
    wchar_t file[MAX_PATH];ULONGLONG then=GetTickCount64();
    for(unsigned i=0;i<n;++i) {
        // A cold codec lookup may consume the normal budget. Allow one
        // different candidate to rescue the folder after a failed lookup.
        if(i>1 && GetTickCount64()-then>180)break;
        auto& choice=*items.order[i];
        if(!Join(file,dir,choice.name))continue;
        if(accept(factory.p,file,choice))return true;
    }
    return false;
}
inline HBITMAP Preview(const wchar_t* dir,UINT side,const Options& opt={},Choice* chosen=nullptr) {
    if(side<minimumPreviewSide)return nullptr;
    side=RenderSide(side);
    HBITMAP image=nullptr;
    TryImages(dir,opt,[&](IWICImagingFactory* factory,PCWSTR file,const Choice& choice){
        image=Image(factory,file,side,opt,choice.format);
        if(image&&chosen)*chosen=choice;
        return image!=nullptr;
    });
    return image;
}
} // namespace ff
