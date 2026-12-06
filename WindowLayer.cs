using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace NeonDeck {
static class WindowLayer {
 [StructLayout(LayoutKind.Sequential)] struct Point {public int X,Y;public Point(int x,int y){X=x;Y=y;}}
 [StructLayout(LayoutKind.Sequential)] struct Size {public int Width,Height;public Size(int w,int h){Width=w;Height=h;}}
 [StructLayout(LayoutKind.Sequential,Pack=1)] struct Blend {public byte Operation,Flags,Alpha,Format;}
 [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
 [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc,IntPtr value);
 [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr value);
 [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
 [DllImport("user32.dll",SetLastError=true)] static extern bool UpdateLayeredWindow(IntPtr window,IntPtr screen,ref Point destination,ref Size size,IntPtr source,ref Point origin,uint key,ref Blend blend,uint flags);
 public static bool Paint(Form form,Action<Graphics> draw){
  if(!form.IsHandleCreated||!form.Visible||form.Width<1||form.Height<1)return true;
  using(var image=new Bitmap(form.Width,form.Height,PixelFormat.Format32bppArgb)){
   using(var graphics=Graphics.FromImage(image)){graphics.Clear(Color.Transparent);draw(graphics);}
   IntPtr dc=CreateCompatibleDC(IntPtr.Zero),bitmap=IntPtr.Zero,previous=IntPtr.Zero;
   try{bitmap=image.GetHbitmap(Color.FromArgb(0));previous=SelectObject(dc,bitmap);var destination=new Point(form.Left,form.Top);var size=new Size(form.Width,form.Height);var origin=new Point(0,0);var blend=new Blend{Alpha=255,Format=1};return UpdateLayeredWindow(form.Handle,IntPtr.Zero,ref destination,ref size,dc,ref origin,0,ref blend,2);}
   finally{if(previous!=IntPtr.Zero)SelectObject(dc,previous);if(bitmap!=IntPtr.Zero)DeleteObject(bitmap);if(dc!=IntPtr.Zero)DeleteDC(dc);}
  }
 }
}
}
