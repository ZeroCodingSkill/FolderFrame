#pragma once
// Single ordered catalogue for automatic selection, pins, change notifications,
// Explorer verbs and removal. Release.ps1 also reads these declarations.
// The first two groups are the exact 0.5.1–0.5.4 registry layout. Append
// groups for later releases. Never sort an already shipped group in place.
namespace ff {
inline constexpr PCWSTR LegacyPhotos[]={
    L".png",L".jpg",L".jpeg",L".jpe",L".bmp",L".gif",L".tif",L".tiff",
    L".jfif"
};
inline constexpr PCWSTR LegacyVideos[]={
    L".mp4",L".m4v",L".mov",L".mkv",L".avi",L".wmv",L".mpeg",L".mpg",
    L".webm",L".ts",L".m2ts",L".mts",L".3gp",L".3g2",L".asf",L".flv",
    L".vob"
};
inline constexpr PCWSTR ModernPhotos[]={
    L".webp",L".heic",L".heif",L".hif",L".avif",L".apng"
};
inline constexpr PCWSTR CameraPhotos[]={
    L".dng",L".cr2",L".cr3",L".nef",L".arw"
};
inline constexpr PCWSTR OtherVideos[]={
    L".3gpp",L".mp4v",L".m2t",L".ogv"
};

// These three groups are only for automatic selection. They do not add
// Explorer verbs. Keep the five registration groups above in shipping order.
enum class Format : unsigned short { None, Photo, Modern, Raw, Video, Document, Package, Note };
namespace formats {
constexpr PCWSTR documents[]={L".pdf",L".doc",L".ppt",L".xls",L".pps",L".hwp",L".rtf"};
constexpr PCWSTR packages[]={L".docx",L".pptx",L".xlsx",L".ppsx",L".hwpx",L".odt",
                            L".odp",L".ods",L".xps",L".oxps",L".epub"};
constexpr PCWSTR notes[]={L".txt",L".csv",L".md"};

// Pack the complete suffix, rejecting prefixes, long and non-ASCII inputs.
// The index below is built by the compiler, with no initialization in Explorer.
constexpr unsigned key(PCWSTR dot){
    if(!dot||*dot!=L'.')return 0;
    unsigned code=0;
    for(unsigned i=1;dot[i];++i){
        if(i>4)return 0;
        auto c=dot[i];
        if(c>=L'A'&&c<=L'Z')c+=L'a'-L'A';
        if((c<L'a'||c>L'z')&&(c<L'0'||c>L'9'))return 0;
        code=(code<<8)|unsigned(c);
    }
    return code;
}
struct Index {
    struct Entry {unsigned code; Format type;};
    Entry items[64]{};
    unsigned count=0;
    bool valid=true;
    template<size_t N>
    constexpr void add(PCWSTR const (&group)[N],Format type){
        for(auto suffix:group){
            const unsigned code=key(suffix);
            if(!code||count==ARRAYSIZE(items)){valid=false;return;}
            unsigned i=count;
            while(i&&items[i-1].code>code){items[i]=items[i-1];--i;}
            if(i&&items[i-1].code==code){valid=false;return;}
            items[i]={code,type};
            ++count;
        }
    }
    constexpr Index(){
        add(LegacyPhotos,Format::Photo);
        add(ModernPhotos,Format::Modern);
        add(CameraPhotos,Format::Raw);
        add(LegacyVideos,Format::Video);
        add(OtherVideos,Format::Video);
        add(documents,Format::Document);
        add(packages,Format::Package);
        add(notes,Format::Note);
    }
    constexpr Format find(PCWSTR dot)const{
        unsigned code=key(dot);
        if(!code)return Format::None;
        unsigned lo=0,hi=count;
        while(lo<hi){
            unsigned mid=(lo+hi)/2;
            if(code==items[mid].code)return items[mid].type;
            if(code<items[mid].code)hi=mid;
            else lo=mid+1;
        }
        return Format::None;
    }
};
inline constexpr Index index{};
static_assert(index.valid,"Check duplicate, long or unsupported suffixes and index capacity");
template<size_t N>
constexpr bool indexed(PCWSTR const (&group)[N], Format type){
    for(auto suffix:group)if(index.find(suffix)!=type)return false;
    return true;
}
static_assert(indexed(LegacyPhotos,Format::Photo)&&indexed(ModernPhotos,Format::Modern)&&
              indexed(CameraPhotos,Format::Raw)&&indexed(LegacyVideos,Format::Video)&&
              indexed(OtherVideos,Format::Video)&&indexed(documents,Format::Document)&&
              indexed(packages,Format::Package)&&indexed(notes,Format::Note),
              "Every registered suffix and automatic format must resolve to its original group");
static_assert(index.find(L".JpeG")==Format::Photo&&index.find(L".3GPP")==Format::Video&&
              index.find(L".DNG")==Format::Raw&&index.find(L".docX")==Format::Package&&
              index.find(L".md")==Format::Note&&index.find(L".jpeg2")==Format::None&&
              index.find(L".jpg.")==Format::None&&index.find(L".")==Format::None);
}
constexpr Format FormatOf(PCWSTR dot){return formats::index.find(dot);}
constexpr bool PhotoFormat(Format f){
    return f==Format::Photo||f==Format::Modern||f==Format::Raw;
}
}
