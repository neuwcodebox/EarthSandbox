// A separate, non-input desktop lets the Windows Player own its swap chain.
// It is never made interactive. Only the opt-in EarthSandbox test is started.
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

public sealed class PlayerDesktop : IDisposable
{
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    struct Startup
    {
        internal int size;
        internal IntPtr reserved;
        internal string desktop;
        internal IntPtr title;
        internal int x,y,width,height,columns,rows,fill,flags;
        internal short show,bytes;
        internal IntPtr extra,input,output,error;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Info
    {
        internal IntPtr process,thread;
        internal int id,threadId;
    }

    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern IntPtr CreateDesktopW(string name,IntPtr device,IntPtr mode,int flags,int access,IntPtr security);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool CreateProcessW(string name,StringBuilder command,IntPtr process,IntPtr thread,
        bool inherit,int flags,IntPtr environment,string folder,ref Startup startup,out Info info);

    [DllImport("kernel32.dll",SetLastError=true)]
    static extern bool GetExitCodeProcess(IntPtr process,out int result);
    IntPtr handle,player;
    readonly string name="EarthSandboxCheck"+Guid.NewGuid().ToString("N");

    public Process Launch(string root,string exe,string args)
    {
        if (handle!=IntPtr.Zero) throw new InvalidOperationException("Desktop already used");
        var builds=Path.GetFullPath(Path.Combine(root,"Builds"))+Path.DirectorySeparatorChar;
        if (!Path.GetFullPath(exe).StartsWith(builds,StringComparison.OrdinalIgnoreCase)
            || Path.GetFileName(exe)!="EarthSandbox.exe" || !args.Contains("-earth-verify "))
            throw new ArgumentException("Expected a local EarthSandbox verification build");
        handle=CreateDesktopW(name,IntPtr.Zero,IntPtr.Zero,0,2,IntPtr.Zero); // DESKTOP_CREATEWINDOW
        if (handle==IntPtr.Zero) throw new Win32Exception();
        var startup=new Startup { size=Marshal.SizeOf(typeof(Startup)),desktop=name };
        var command=new StringBuilder("\""+exe+"\" "+args);
        Info info;
        if (!CreateProcessW(exe,command,IntPtr.Zero,IntPtr.Zero,false,0,IntPtr.Zero,root,ref startup,out info))
            throw new Win32Exception();
        CloseHandle(info.thread);
        player=info.process;
        return Process.GetProcessById(info.id);
    }

    public int ExitCode()
    {
        int result;
        if (!GetExitCodeProcess(player,out result)) throw new Win32Exception();
        return result;
    }

    public void Dispose()
    {
        if (player!=IntPtr.Zero) CloseHandle(player);
        player=IntPtr.Zero;
        if (handle!=IntPtr.Zero) CloseDesktop(handle);
        handle=IntPtr.Zero;
    }
}
