using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// Settings only. No shell registration, sample folder, active wallpaper query or
// thumbnail-cache work is necessary to show the comparison.
internal sealed class FolderExample {
    internal static readonly Lazy<FolderExample> Current=new Lazy<FolderExample>(()=>
        new FolderExample(LoadBloom(Environment.GetFolderPath(Environment.SpecialFolder.Windows)),
                          FolderLayer(5),FolderLayer(6)));

    internal readonly bool IsBloom;
    internal readonly DrawingImage Before,After;

    // The same blue image appears in light, dark and high contrast. Prefer the
    // normal light wallpaper, then its smaller copy, then the dark variants.
    // Check the original bytes before decoding. A company or user may have
    // replaced even a system wallpaper with a personal or branded image.
    internal static BitmapSource LoadBloom(string windows) {
        if(String.IsNullOrWhiteSpace(windows))return null;
        return ReadStock(windows,@"Web\Wallpaper\Windows\img0.jpg",
                         "A37491A5E479E191CFE547B484426037455CE8AACFF7AB15F91925330C24864F")
            ?? ReadStock(windows,@"Web\4K\Wallpaper\Windows\img0_1920x1200.jpg",
                         "7F78C8EFDC6462B80722160290BB24DA278A6AD5E12836E5FBBAFE2782B5F515")
            ?? ReadStock(windows,@"Web\Wallpaper\Windows\img19.jpg",
                         "D54262032574B15CCF541E40FA13475FFB39D8682C19383E917F3ED5E8BBCA71")
            ?? ReadStock(windows,@"Web\4K\Wallpaper\Windows\img19_1920x1200.jpg",
                         "FB0133AD0416C7D5C1B42D43874847EFDAA51ECA9159BD41A97279D57258279A");
    }

    static BitmapSource ReadStock(string windows,string relative,string expected) {
        try {
            string path=windows;
            foreach(var part in relative.Split('\\')) {
                path=Path.Combine(path,part);
                if((File.GetAttributes(path)&(FileAttributes.ReparsePoint|FileAttributes.Offline))!=0)return null;
            }
            using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                if(file.Length<=0 || file.Length>4*1024*1024)return null;
                using(var hash=SHA256.Create())
                    if(BitConverter.ToString(hash.ComputeHash(file)).Replace("-","")!=expected)return null;
                file.Position=0;
                var bitmap=new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption=BitmapCacheOption.OnLoad;
                bitmap.CreateOptions=BitmapCreateOptions.IgnoreColorProfile;
                bitmap.StreamSource=file;
                bitmap.DecodePixelWidth=416;
                bitmap.EndInit();
                bitmap.Freeze();
                return bitmap;
            }
        } catch(IOException){} catch(UnauthorizedAccessException){} catch(System.Security.SecurityException){}
          catch(NotSupportedException){} catch(CryptographicException){} catch(COMException){}
        return null;
    }

    [DllImport("user32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern uint PrivateExtractIconsW(string module,int item,int width,int height,
        out IntPtr icon,out uint id,uint count,uint flags);
    [DllImport("user32.dll")]static extern bool DestroyIcon(IntPtr icon);

    // Use the same local rear artwork as src/Preview.h. A different OS build
    // can have different resources, so check that each layer fits this layout.
    static BitmapSource FolderLayer(int index) {
        IntPtr icon=IntPtr.Zero;
        try {
            if(PrivateExtractIconsW(Path.Combine(Environment.SystemDirectory,"imageres.dll"),-index,
                 256,256,out icon,out _,1,0)!=1 || icon==IntPtr.Zero)return null;
            var frame=Imaging.CreateBitmapSourceFromHIcon(icon,Int32Rect.Empty,BitmapSizeOptions.FromEmptyOptions());
            if(frame.PixelWidth!=256 || frame.PixelHeight!=256)return null;
            var converted=new FormatConvertedBitmap(frame,PixelFormats.Bgra32,null,0);
            var pixel=new byte[4];
            bool Yellow(int x,int y) {
                converted.CopyPixels(new Int32Rect(x,y,1,1),pixel,4,0);
                return pixel[3]>180 && pixel[2]>180 && pixel[1]>120 && pixel[0]<180;
            }
            if(!Yellow(90,177) || Yellow(46,52)!=(index==5))return null;
            converted.Freeze();
            return converted;
        } catch(EntryPointNotFoundException){} catch(ArgumentException){} catch(COMException){}
          catch(NotSupportedException){}
        finally { if(icon!=IntPtr.Zero)DestroyIcon(icon); }
        return null;
    }

    internal FolderExample(BitmapSource wallpaper,ImageSource rear,ImageSource flap) {
        IsBloom=wallpaper!=null;
        ImageSource artwork=wallpaper??(ImageSource)AbstractSample();
        Before=Draw(artwork,rear,flap,true);
        After=Draw(artwork,rear,null,false);
    }

    static DrawingImage Draw(ImageSource artwork,ImageSource rear,ImageSource flap,bool covered) {
        var group=new DrawingGroup();
        using(var dc=group.Open()) {
            var canvas=new Rect(0,0,256,256);
            dc.DrawRectangle(Brushes.Transparent,null,canvas);
            if(rear!=null)dc.DrawImage(rear,canvas);
            else dc.DrawGeometry(new LinearGradientBrush(Color.FromRgb(255,197,19),Color.FromRgb(223,155,29),60),null,
                Geometry.Parse("M17,46 Q17,34 29,34 H90 Q99,34 104,41 L118,58 H229 Q241,58 241,70 V198 Q241,210 229,210 H29 Q17,210 17,198 Z"));
            // The reference Windows thumbnail fills the rounded opening and
            // trims the sides slightly. The provider fits the complete 16:10
            // image into 208 x 137, centered on (128,134) as in Preview.h.
            if(covered)dc.PushClip(new RectangleGeometry(new Rect(24,66,208,135),7,7));
            dc.DrawImage(artwork,covered?new Rect(20,66,216,135):new Rect(24,69,208,130));
            if(covered) {
                dc.Pop();
                if(flap!=null)dc.DrawImage(flap,canvas);
                else dc.DrawGeometry(new LinearGradientBrush(Color.FromRgb(255,233,165),Color.FromRgb(255,200,54),70),null,
                    Geometry.Parse("M17,152 Q17,140 29,140 H91 C104,140 109,128 121,128 H229 Q241,128 241,140 V194 Q241,206 229,206 H29 Q17,206 17,194 Z"));
            }
        }
        var output=new DrawingImage(group);
        output.Freeze();
        return output;
    }

    // A generic blue pattern if none of the four stock files is available.
    // This is never labelled as Bloom.
    static DrawingImage AbstractSample() {
        var group=new DrawingGroup();
        using(var dc=group.Open()) {
            dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(182,230,255),Color.FromRgb(88,163,245),60),
                             null,new Rect(0,0,208,130));
            dc.PushClip(new RectangleGeometry(new Rect(0,0,208,130)));
            for(int i=0;i<5;i++) {
                var brush=new LinearGradientBrush(Color.FromRgb(41,184,255),Color.FromRgb(9,36,153),60);
                dc.DrawEllipse(brush,null,new Point(145-i*14,142+i*9),104-i*8,116-i*5);
            }
            dc.Pop();
        }
        var result=new DrawingImage(group);
        result.Freeze();
        return result;
    }
}
