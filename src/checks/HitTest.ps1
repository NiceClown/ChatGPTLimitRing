$ErrorActionPreference='Stop'
$base=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$p=Start-Process -FilePath (Join-Path $base 'ChatGPTLimitRing.exe') -ArgumentList '--status' -WindowStyle Hidden -PassThru -Wait
if($p.ExitCode -ne 0){throw 'The ring is not running.'}
$current = Get-Content -LiteralPath (Join-Path $base 'status.json') -Raw | ConvertFrom-Json
Add-Type -TypeDefinition @"
using System;
using System.Text;
using System.Runtime.InteropServices;
public static class PassThrough {
 [StructLayout(LayoutKind.Sequential)] public struct Point { public int X,Y; }
 [StructLayout(LayoutKind.Sequential)] public struct Box {public int Left,Top,Right,Bottom;}
 [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point point);
 [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h,uint code);
 [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h,uint flag);
 [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h,out Box r);
 [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowLong(IntPtr h,int field);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern IntPtr SendMessageTimeout(IntPtr h, uint msg,IntPtr w,IntPtr l,uint mode,uint ms,out IntPtr result);
 [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr d);
 public static string Verify(IntPtr ring,IntPtr bar) {
  var old=SetThreadDpiAwarenessContext(new IntPtr(-4));
  try {
   Box b;
   if(!GetWindowRect(ring,out b) || !IsWindowVisible(ring))return "Hidden";
   int styles=GetWindowLong(ring,-20); int count=0,through=0;
   for(int x=b.Left;x<b.Right;x++){
    for(int y=b.Top;y<b.Bottom;y++){
     count++;
     if(GetAncestor(WindowFromPoint(new Point{X=x,Y=y}),2)==bar)through++;
    }
   }
   IntPtr ht;
   int pos=(((b.Bottom+b.Top)/2)<<16)|((b.Right-2)&0xffff);
   var ok=SendMessageTimeout(ring,0x84,IntPtr.Zero,new IntPtr(pos),2,750,out ht);
   int needed=0x080800a0;
   return "bounds="+b.Left+","+b.Top+","+(b.Right-b.Left)+"x"+(b.Bottom-b.Top)+" passToTaskbar="+through+"/"+count+
   " styles="+((styles&needed)==needed)+" ex=0x"+styles.ToString("X")+" HTTRANSPARENT="+(ok!=IntPtr.Zero&&ht.ToInt64()==-1)+
   " foreground="+(GetForegroundWindow()==ring)+" immediatelyAboveBar="+(GetWindow(bar,3)==ring);
  }finally{SetThreadDpiAwarenessContext(old);}
 }
}
"@
foreach($t in $current.targets){[PassThrough]::Verify([IntPtr]$t.hwnd,[IntPtr]$t.bar)}
