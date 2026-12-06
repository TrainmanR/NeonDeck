using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace NeonDeck {
sealed class WindowsPalette {
 public bool Light;
 public Color Background,Surface,Text,Muted,Accent,Border;
}
static class WindowsAppearance {
 [DllImport("dwmapi.dll")] static extern int DwmGetColorizationColor(out uint color,out bool opaque);
 [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window,int attribute,ref int value,int size);
 [DllImport("uxtheme.dll",CharSet=CharSet.Unicode)] static extern int SetWindowTheme(IntPtr window,string subApp,string subId);
 public static WindowsPalette Read(bool taskbar=false){
  bool light=true;
  try{using(var key=Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize")){light=Convert.ToInt32(key==null?1:key.GetValue(taskbar?"SystemUsesLightTheme":"AppsUseLightTheme",1))!=0;}}catch{}
  Color accent=SystemColors.Highlight;
  try{uint value;bool opaque;if(DwmGetColorizationColor(out value,out opaque)==0)accent=Color.FromArgb((int)((value>>16)&255),(int)((value>>8)&255),(int)(value&255));}catch{}
  if(SystemInformation.HighContrast)return new WindowsPalette{Light=true,Background=SystemColors.Window,Surface=SystemColors.Control,Text=SystemColors.WindowText,Muted=SystemColors.WindowText,Accent=SystemColors.Highlight,Border=SystemColors.WindowText};
  // Keep the selected accent legible on either taskbar appearance.
  if(light&&accent.GetBrightness()>.67f)accent=ControlPaint.Dark(accent);
  if(!light&&accent.GetBrightness()<.3f)accent=ControlPaint.Light(accent);
  return new WindowsPalette{Light=light,Background=light?Color.FromArgb(243,243,243):Color.FromArgb(32,32,32),Surface=light?Color.FromArgb(250,250,250):Color.FromArgb(43,43,43),Text=light?Color.FromArgb(26,26,26):Color.FromArgb(245,245,245),Muted=light?Color.FromArgb(83,83,83):Color.FromArgb(190,190,190),Accent=accent,Border=light?Color.FromArgb(218,218,218):Color.FromArgb(66,66,66)};
 }
 public static bool ThemeMessage(int message){return message==0x001a||message==0x031a||message==0x0320||message==0x007e;}
 public static void Apply(Form form){
  var palette=Read();ApplyControl(form,palette);
  ApplyFrame(form);
  form.Invalidate(true);
 }
 public static void ApplyFrame(Form form,bool taskbar=false){var palette=Read(taskbar);if(form.IsHandleCreated)try{int dark=palette.Light?0:1;DwmSetWindowAttribute(form.Handle,20,ref dark,4);int rounded=2;DwmSetWindowAttribute(form.Handle,33,ref rounded,4);}catch{}}
 static void ApplyControl(Control control,WindowsPalette palette){
  string role=control.Tag as string??"";
  control.BackColor=role=="surface"||control is TextBoxBase||control is Button?palette.Surface:control.Parent!=null?control.Parent.BackColor:palette.Background;
  control.ForeColor=role=="accent"?palette.Accent:role=="muted"?palette.Muted:palette.Text;
  var button=control as Button;if(button!=null){button.FlatAppearance.BorderColor=palette.Border;button.FlatAppearance.MouseOverBackColor=palette.Surface;}
  if(control.IsHandleCreated&&(control is TextBoxBase||control is ListView))try{SetWindowTheme(control.Handle,palette.Light?"Explorer":"DarkMode_Explorer",null);}catch{}
  foreach(Control child in control.Controls)ApplyControl(child,palette);
 }
}
class WindowsForm : Form {
 protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);WindowsAppearance.Apply(this);}
 protected override void OnShown(EventArgs e){WindowsAppearance.Apply(this);base.OnShown(e);}
 protected override void WndProc(ref Message message){base.WndProc(ref message);if(WindowsAppearance.ThemeMessage(message.Msg)&&IsHandleCreated&&!IsDisposed)WindowsAppearance.Apply(this);}
}
sealed class WindowsMenuColors : ProfessionalColorTable {
 WindowsPalette P {get{return WindowsAppearance.Read(true);}}
 public override Color ToolStripDropDownBackground{get{return P.Background;}}
 public override Color ImageMarginGradientBegin{get{return P.Background;}}
 public override Color ImageMarginGradientMiddle{get{return P.Background;}}
 public override Color ImageMarginGradientEnd{get{return P.Background;}}
 public override Color MenuBorder{get{return P.Border;}}
 public override Color MenuItemSelected{get{return P.Surface;}}
 public override Color MenuItemBorder{get{return P.Border;}}
 public override Color SeparatorDark{get{return P.Border;}}
 public override Color SeparatorLight{get{return P.Border;}}
}
}
