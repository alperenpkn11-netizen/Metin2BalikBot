using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Metin2BalikBot;
internal static class DualWindow
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h, out Rect r);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point p);
    [DllImport("user32.dll")] private static extern IntPtr GetAncestor(IntPtr h,uint flags);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern int GetWindowText(IntPtr h,System.Text.StringBuilder text,int count);
    private static readonly SemaphoreSlim input = new(1,1);
    private static readonly HashSet<IntPtr> running = new();
    private static readonly object sync = new();
    public static bool AnyRunning { get { lock(sync) return running.Count>0; } }
    public static bool Emergency => (GetAsyncKeyState(0x77)&0x8000)!=0 ||
        (Cursor.Position.X>=0 && Cursor.Position.X<=2 && Cursor.Position.Y>=0 && Cursor.Position.Y<=2);
    public static IntPtr At(Point p) => GetAncestor(WindowFromPoint(p),2);
    public static string Title(IntPtr h)
    {
        var s=new System.Text.StringBuilder(512);
        GetWindowText(h,s,s.Capacity);
        return s.ToString();
    }
    public static uint ProcessId(IntPtr h) { GetWindowThreadProcessId(h,out uint pid); return pid; }
    public static bool TryBounds(IntPtr h,out Rectangle bounds)
    {
        bounds=Rectangle.Empty;
        if(h==IntPtr.Zero || !IsWindow(h) || !IsWindowVisible(h) || IsIconic(h) ||
            !GetWindowRect(h,out var r)) return false;
        bounds=Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom);
        return bounds.Width>=100 && bounds.Height>=100;
    }
    public static bool CanSelect(IntPtr h) => TryBounds(h,out _) &&
        ProcessId(h)!=(uint)Environment.ProcessId && !string.IsNullOrWhiteSpace(Title(h));
    public static bool Claim(IntPtr h) { lock(sync) return running.Add(h); }
    public static void Release(IntPtr h) { lock(sync) running.Remove(h); }
    public static bool Visible(IntPtr h, Rectangle r)
    {
        if(!TryBounds(h,out var b) || !b.Contains(r) || r.Width<=0 || r.Height<=0) return false;
        return At(new Point(r.Left,r.Top))==h && At(new Point(r.Right-1,r.Top))==h &&
            At(new Point(r.Left,r.Bottom-1))==h && At(new Point(r.Right-1,r.Bottom-1))==h &&
            At(new Point(r.Left+r.Width/2,r.Top+r.Height/2))==h;
    }
    public static async Task SendAsync(IntPtr h,uint pid,Size size,Point? relative, CancellationToken token)
    {
        await input.WaitAsync(token);
        try
        {
            token.ThrowIfCancellationRequested();
            if(Emergency) throw new OperationCanceledException();
            if(!TryBounds(h,out var bounds) || bounds.Size!=size || ProcessId(h)!=pid)
                throw new InvalidOperationException("Oyun penceresi kapali veya boyutu degisti.");
            await EnsureFocusAsync(h,pid,size,token);
            token.ThrowIfCancellationRequested();
            if(relative.HasValue)
            {
                if(!TryBounds(h,out var b) || b.Size!=size) throw new InvalidOperationException("Pencere boyutu degisti.");
                var p=new Point(b.X+relative.Value.X,b.Y+relative.Value.Y);
                if(!b.Contains(p) || At(p)!=h) throw new InvalidOperationException("Yem noktasi kapali veya pencere disinda.");
                NativeInput.RightClick(p,h,token);
            }
            else NativeInput.PressSpace(h,token);
        }
        finally { input.Release(); }
    }
    [DllImport("user32.dll",EntryPoint="SendMessageTimeoutW",SetLastError=true)]
    private static extern IntPtr SendMessageTimeout(IntPtr h,uint msg,UIntPtr wp,IntPtr lp,uint flags,uint timeout,out UIntPtr result);
    internal static bool CaptionAt(IntPtr h,Point p)
    {
        if(At(p)!=h || p.X<short.MinValue || p.X>short.MaxValue ||
           p.Y<short.MinValue || p.Y>short.MaxValue) return false;
        int packed=unchecked((int)((uint)(ushort)p.X | ((uint)(ushort)p.Y<<16)));
        return SendMessageTimeout(h,0x0084,UIntPtr.Zero,new IntPtr(packed),0x0002,80,out UIntPtr hit)!=IntPtr.Zero
            && hit.ToUInt64()==2; // HTCAPTION, never game content or window buttons.
    }
    private static bool FindCaption(IntPtr h,Rectangle b,out Point point)
    {
        foreach(int y in new[]{12,18,24,30})
        {
            foreach(int x in new[]{b.Width/2,b.Width/3,b.Width/4})
            {
                var p=new Point(b.X+x,b.Y+y);
                if(b.Contains(p)&&CaptionAt(h,p)) { point=p; return true; }
            }
        }
        point=Point.Empty; return false;
    }
    private static async Task EnsureFocusAsync(IntPtr h,uint pid,Size size,CancellationToken token)
    {
        if(Focused(h)) return;
        bool accepted=SetForegroundWindow(h);
        await Task.Delay(70,token);
        if(Focused(h)) return;
        // Wait for normal foreground activation before trying a normal title-bar click.
        for(int i=0;i<5;i++)
        {
            token.ThrowIfCancellationRequested();
            if(Emergency) throw new OperationCanceledException();
            await Task.Delay(60,token);
            if(Focused(h)) return;
        }
        if(!TryBounds(h,out var b)||b.Size!=size||ProcessId(h)!=pid)
            throw new InvalidOperationException("Pencere degisti; odaklama iptal edildi.");
        if(!FindCaption(h,b,out Point caption))
            throw new InvalidOperationException("Pencere odagi reddedildi; gorunur baslik cubugu bulunamadi. Oyunlari yan yana acin.");
        token.ThrowIfCancellationRequested();
        if(Emergency) throw new OperationCanceledException();
        if(Focused(h)) return;
        // Only a verified, visible title-bar location may be clicked.
        var old=Cursor.Position;
        try
        {
            Cursor.Position=caption;
            if(!TryBounds(h,out var current)||current!=b||ProcessId(h)!=pid||
                !CaptionAt(h,caption)||Cursor.Position!=caption)
                throw new InvalidOperationException("Baslik cubugu konumu degisti; tiklama iptal edildi.");
            NativeInput.ClickCaption(caption,h,token);
        }
        finally { if(Cursor.Position==caption&&!Emergency) Cursor.Position=old; }
        for(int i=0;i<8;i++)
        {
            token.ThrowIfCancellationRequested();
            if(Emergency) throw new OperationCanceledException();
            await Task.Delay(65,token);
            if(Focused(h)) { await Task.Delay(70,token); if(Focused(h)) return; }
        }
        throw new InvalidOperationException($"Pencere odagi alinamadi (Windows izin={accepted}); komut gonderilmedi.");
    }
    public static bool BringForCalibration(IntPtr h)
    {
        if(!TryBounds(h,out _)) return false;
        return Focused(h) || SetForegroundWindow(h);
    }
    public static bool Focused(IntPtr h) => GetForegroundWindow()==h;
}
