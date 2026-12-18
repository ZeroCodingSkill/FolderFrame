#pragma once
#include "FolderChoices.h"

namespace ff {
// The artwork comes from the same Windows resources as the comparison in
// Settings. At the reference size these four points lie outside [24,232).
// At smaller sizes independent rounding can put the left sample on the
// first photo column. Keep both samples strictly outside the widest cover.
namespace saved {
constexpr int sampleX[]={20,235},sampleY[]={160,187};
constexpr UINT minimumFlapSide=32;
constexpr UINT samplePixel(int point,UINT side){
    return UINT(2*point+1)*side/(2*artwork::reference);
}
constexpr UINT sampleColumn(UINT x,UINT side){
    const UINT col=samplePixel(sampleX[x],side);
    const auto width=artwork::scale(side,artwork::coverWidth);
    const auto left=UINT(artwork::left(side,width)),end=left+UINT(width);
    if(!x)return col<left?col:left-1;
    return col>=end?col:end;
}
constexpr bool clearOfCover(UINT side){
    const auto w=artwork::scale(side,artwork::coverWidth);
    const auto left=UINT(artwork::left(side,w));
    const auto a=sampleColumn(0,side),b=sampleColumn(1,side);
    return a>0&&a<left&&b>=left+UINT(w)&&b+1<side&&
           samplePixel(sampleY[0],side)>0&&samplePixel(sampleY[1],side)+1<side;
}
static_assert(artwork::everySize<minimumFlapSide,UINT(maximumStoredSide),clearOfCover>(),
              "Do not inspect cover pixels or the exterior border for a front flap");
struct Palette {
    DWORD front[2][2]{};
    bool usable=false;
};
inline bool nearColor(DWORD a,DWORD b,int tolerance){
    for(unsigned bit=0;bit<32;bit+=8){
        int delta=int((a>>bit)&255)-int((b>>bit)&255);
        if(delta < -tolerance||delta>tolerance)return false;
    }
    return true;
}
inline BOOL CALLBACK readPalette(PINIT_ONCE,void* data,void**){
    auto& pattern=*static_cast<Palette*>(data);
    wchar_t module[MAX_PATH]{};
    auto length=GetSystemDirectoryW(module,ARRAYSIZE(module));
    if(!length||length>=ARRAYSIZE(module)||
       FAILED(StringCchCatW(module,ARRAYSIZE(module),L"\\imageres.dll")))return TRUE;
    Surface front(256),rear(256);
    if(!front.bits||!rear.bits||!front.drawIcon(module,-6)||!rear.drawIcon(module,-5))return TRUE;
    // A different Windows theme or icon layout must be safe to ignore.
    for(unsigned y=0;y<2;++y)for(unsigned x=0;x<2;++x){
        auto at=sampleY[y]*256+sampleX[x];
        DWORD a=front.bits[at],b=rear.bits[at];
        if((a>>24)<248||(b>>24)<248||nearColor(a,b,30))return TRUE;
        pattern.front[y][x]=a;
    }
    pattern.usable=true;
    return TRUE;
}
// A batch may inspect several cache tiers for each visible folder. Keep one
// compatible DC on this thread until the batch ends. A row up to 256 px uses
// the caller's stack. Reuse one larger buffer only if such a row is needed.
struct Scanlines {
    HDC dc=nullptr;
    DWORD* wide=nullptr;
    UINT capacity=0;
    Scanlines()=default;
    Scanlines(const Scanlines&)=delete;
    Scanlines& operator=(const Scanlines&)=delete;
    ~Scanlines(){
        if(wide)HeapFree(GetProcessHeap(),0,wide);
        if(dc)DeleteDC(dc);
    }
    const DWORD* read(HBITMAP bitmap,UINT side,UINT line,DWORD (&local)[256]){
        if(!bitmap||line>=side||side>UINT(maximumStoredSide))return nullptr;
        if(!dc)dc=CreateCompatibleDC(nullptr);
        if(!dc)return nullptr;
        DWORD* row=local;
        if(side>ARRAYSIZE(local)){
            if(side>capacity){
                if(wide)HeapFree(GetProcessHeap(),0,wide);
                wide=static_cast<DWORD*>(HeapAlloc(GetProcessHeap(),0,side*sizeof(DWORD)));
                capacity=wide?side:0;
                if(!wide)return nullptr;
            }
            row=wide;
        }
        // The shared bitmap belongs to Windows. A positive height counts
        // from the bottom. Never select it into our DC or retain its handle.
        BITMAPINFO bi{};
        bi.bmiHeader.biSize=sizeof(BITMAPINFOHEADER);
        bi.bmiHeader.biWidth=LONG(side);
        bi.bmiHeader.biHeight=LONG(side);
        bi.bmiHeader.biPlanes=1;
        bi.bmiHeader.biBitCount=32;
        bi.bmiHeader.biCompression=BI_RGB;
        return GetDIBits(dc,bitmap,line,1,row,&bi,DIB_RGB_COLORS)==1?row:nullptr;
    }
};
inline bool hasFlap(Scanlines& rows,ISharedBitmap* image,UINT side){
    // Below 32 px there is no safe gap between the cover and the flap
    // samples. Alpha repairs still work there. Never guess from photo pixels.
    if(!image||side<minimumFlapSide||side>UINT(maximumStoredSide))return false;
    static INIT_ONCE once=INIT_ONCE_STATIC_INIT;
    static Palette colors{};
    if(!InitOnceExecuteOnce(&once,readPalette,&colors,nullptr)||!colors.usable)return false;
    HBITMAP bitmap=nullptr;
    if(FAILED(image->GetSharedBitmap(&bitmap))||!bitmap)return false;
    DWORD local[256];
    for(unsigned y=0;y<2;++y){
        UINT at=samplePixel(sampleY[y],side);
        const auto row=rows.read(bitmap,side,side-1-at,local);
        if(!row)return false;
        for(unsigned x=0;x<2;++x){
            UINT col=sampleColumn(x,side);
            if(!nearColor(row[col],colors.front[y][x],8))return false;
        }
    }
    return true;
}

// Only a match with the actual native artwork reaches this guard. A folder
// with no usable preview should keep the Windows image, without recurring
// codec lookups on every scroll. Hold no paths, file names or media data.
inline bool beginCheck(const ObjectId& id,const FILETIME& modified,const FolderChoices& choices){
    struct Visit {
        ObjectId id;
        FILETIME modified;
        ULONGLONG until;
        bool pinned;
    };
    static Visit recent[128]{};
    static unsigned cursor=0;
    static SRWLOCK lock=SRWLOCK_INIT;
    auto now=GetTickCount64();
    AcquireSRWLockExclusive(&lock);
    for(const auto& entry:recent){
        if(entry.until>now&&entry.id.same(id)&&entry.pinned==choices.pinned&&
           !CompareFileTime(&entry.modified,&modified)){
            ReleaseSRWLockExclusive(&lock);
            return false;
        }
    }
    recent[cursor++%ARRAYSIZE(recent)]={id,modified,now+30000,choices.pinned};
    ReleaseSRWLockExclusive(&lock);
    return true;
}
inline bool canReplace(PCWSTR path){
    ObjectId id{};
    FILETIME modified{};
    if(!id.read(path,true,&modified))return false;
    FolderChoices before{};
    before.read(path,&id);
    if(before.hidden||!beginCheck(id,modified,before))return false;
    // Use the provider's real order, direct-child limits, pin identity and
    // decoder checks. A suffix alone cannot prove that a frame is available.
    bool found=TryCover(path,before,[](IWICImagingFactory* factory,PCWSTR file,const Choice& choice){
        Ref<IWICBitmapDecoder> decoder;
        Ref<IWICBitmapFrameDecode> frame;
        Ref<IWICBitmap> content;
        return CoverSource(factory,file,choice.format,decoder,frame,content);
    });
    if(!found)return false;
    FolderChoices after{};
    after.read(path);
    return before.same(after);
}
}
}
