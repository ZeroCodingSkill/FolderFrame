using System;
using System.IO;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security;

// A detail is safe for the UI only when the product supplied the text.
// Preserve the original exception hierarchy for transaction rollback.
internal sealed class InstallIOException : IOException {
    internal InstallIOException(string explanation):base(explanation){}
}
internal sealed class InstallStateException : InvalidOperationException {
    internal InstallStateException(string explanation):base(explanation){}
}
internal static class Messages {
    const ushort EnglishUS=0x0409;
    [DllImport("user32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int MessageBoxExW(IntPtr parent,string text,string title,uint options,ushort language);
    internal static void Alert(string text,bool warning=true){
        MessageBoxExW(IntPtr.Zero,text,"FolderFrame",warning?0x30u:0x40u,EnglishUS);
    }
    internal const string RestoreFailed="FolderFrame has been uninstalled, but Windows couldn’t clear saved thumbnails. In Windows Settings, go to System > Storage > Temporary files. Make sure only Thumbnails is selected, then select Remove files.";
    internal static bool ConfirmRemoval(){
        return MessageBoxExW(IntPtr.Zero,
            "Uninstall FolderFrame?\n\nThis removes your cover choices and app settings. Windows may show previews you’ve hidden. To restore previews in closed folders, Windows will clear all saved file and folder thumbnails for this account. Thumbnails may take a moment to reappear. Your original files won’t change.\n\nTo keep saved thumbnails, select No, then uninstall from the FolderFrame app and leave the option to restore previews unchecked.",
            "FolderFrame",0x04u|0x20u|0x100u,EnglishUS)==6;
    }
    internal static string Explain(Exception error){
        if(error is InstallIOException||error is InstallStateException)return error.Message;
        // Error messages from Windows and the runtime can be localized or include
        // a personal path. Show a specific English action and an invariant code.
        int hr=error.HResult;
        string reason;
        if(error is UnauthorizedAccessException||error is SecurityException||hr==unchecked((int)0x80070005))
            reason="Windows denied access. Sign in with the account you used to install FolderFrame and choose a folder on this PC where you can save files.";
        else if(error is PathTooLongException||hr==unchecked((int)0x800700CE))
            reason="The file path is too long. Extract FolderFrame to a folder with a shorter path on this PC.";
        else if(error is FileNotFoundException||error is DirectoryNotFoundException)
            reason="A required file is missing. Extract all the files to a folder on this PC, then open FolderFrame-Setup.exe.";
        else if(hr==unchecked((int)0x80070020)||hr==unchecked((int)0x80070021))
            reason="A file is in use. Close other copies of FolderFrame and try again.";
        else if(hr==unchecked((int)0x80070070))
            reason="There isn’t enough space on this drive. Free up some space and try again.";
        else if(error is BadImageFormatException)
            reason="Windows couldn’t load a FolderFrame file. Make sure you’re using an x64 PC, then download and extract FolderFrame again.";
        else if(error is IOException)
            reason="Windows couldn’t read or save a file. Check the FolderFrame folder and try again.";
        else if(error is COMException)
            reason="File Explorer couldn’t complete the request. Check your folder preview settings and try again.";
        else reason="FolderFrame couldn’t finish making changes. Reopen FolderFrame and run the compatibility check.";
        return reason+"\n\nError code 0x"+hr.ToString("X8",CultureInfo.InvariantCulture);
    }
}
