// Used only by CheckPlayer.ps1 -Window. Attach the launched Player's delayed
// window to our own offscreen host. Never activate it or send OS input.
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

public static class PlayerHost
{
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hWnd,int style);
    delegate bool Visit(IntPtr window,IntPtr data);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent,Visit visit,IntPtr data);
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr window,out int process);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)]
    static extern int GetClassName(IntPtr window,StringBuilder name,int size);
    [DllImport("user32.dll",EntryPoint="GetWindowLongPtrW")]
    static extern IntPtr GetWindowLongPtr(IntPtr window,int index);
    [DllImport("user32.dll")] static extern IntPtr GetParent(IntPtr window);
    [DllImport("user32.dll")] static extern IntPtr SetParent(IntPtr child,IntPtr root);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window,IntPtr after,
        int x,int y,int width,int height,int flags);

    public static bool Attach(Process player,IntPtr root,int width,int height,int left,int top)
    {
        player.Refresh();
        if (player.HasExited) return false;
        IntPtr child=IntPtr.Zero;
        EnumChildWindows(root,(w,d) =>
        {
            GetWindowThreadProcessId(w,out int pid);
            if (pid!=player.Id) return true;
            var name=new StringBuilder(128);
            GetClassName(w,name,128);
            if (name.ToString()!="UnityWndClass") return true;
            child=w;
            return false;
        },IntPtr.Zero);
        // GWLP_USERDATA bit 0 signals that Unity can be safely resized.
        if (child==IntPtr.Zero || (GetWindowLongPtr(child,-21).ToInt64()&1)==0) return false;
        SetParent(child,root);
        if (GetParent(child)!=root) return false;
        const int ShowWithoutActivation=0x0040 | 0x0010;
        ShowWindow(child,4); // SW_SHOWNOACTIVATE, even for the delayed child
        bool placed=SetWindowPos(root,new IntPtr(1),left,top,width,height,ShowWithoutActivation)
            && SetWindowPos(child,IntPtr.Zero,0,0,width,height,ShowWithoutActivation);
        return placed && IsWindowVisible(root) && IsWindowVisible(child);
    }
}
