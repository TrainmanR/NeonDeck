using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Forms;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace NeonDeck {
static class Native {
 [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left,Top,Right,Bottom; }
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] public static extern IntPtr FindWindow(string c,string t);
 [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h,out Rect r);
 [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
 [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] public static extern int GetClassName(IntPtr h,System.Text.StringBuilder text,int max);
 [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h,IntPtr a,int x,int y,int w,int d,uint flags);
 [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
 [DllImport("user32.dll")] public static extern bool SetProcessDpiAwarenessContext(IntPtr c);
 public delegate bool EnumProc(IntPtr h,IntPtr p);
 [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc fn,IntPtr p);
 [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr parent,EnumProc fn,IntPtr p);
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h,System.Text.StringBuilder text,int max);
 [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h,out uint id);
 [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h,uint msg,IntPtr w,IntPtr l);
}
class Deck : Form {
 bool followWindows=true,renderingLayer,layerFallback;
 WindowsPalette appearance=WindowsAppearance.Read(true);
 bool NativeLook {get{return followWindows||SystemInformation.HighContrast;}}
 Color Pink {get{return NativeLook?appearance.Accent:Color.FromArgb(255,71,177);}}
 Color Cyan {get{return NativeLook?appearance.Accent:Color.FromArgb(73,233,255);}}
 readonly System.Windows.Forms.Timer animation=new System.Windows.Forms.Timer();
 readonly System.Windows.Forms.Timer poll=new System.Windows.Forms.Timer();
 readonly System.Windows.Forms.Timer placement=new System.Windows.Forms.Timer();
 GlobalSystemMediaTransportControlsSessionManager manager;
 GlobalSystemMediaTransportControlsSession session;
 string title="Connecting to Spotify", artist="NEON DECK", identity="";
 Bitmap art; bool playing, effects=true, busy, moving, canPrevious, canNext, canToggle, canSeek;
 double progress, phase; DateTime sampled=DateTime.UtcNow; TimeSpan position,duration,start;
 float scale=1; int hover=-1; readonly bool demo; bool started;
 DateTime nextArtworkAttempt=DateTime.MinValue;
 string lastError="",placementState="Starting";
 Task<List<Tuple<int,int>>> gapProbe;
 Native.Rect gapProbeBounds;
 readonly string dataDir;
 readonly NotifyIcon tray=new NotifyIcon();
 readonly ToolTip tips=new ToolTip();
 readonly string prefs; bool startWithWindows;
 readonly SpotifyQueueClient queueClient;
 readonly CancellationTokenSource lifetime=new CancellationTokenSource();
 QueueSnapshot queueSnapshot;
 QueueWindow queueWindow;
 string queueMessage="Connect Spotify for upcoming songs";
 bool queueBusy,queueStale,connectingQueue;
 DateTime nextQueueRequest=DateTime.MinValue;
 DateTime lastQueueAttempt=DateTime.MinValue;
 readonly System.Windows.Forms.Timer queueTimer=new System.Windows.Forms.Timer();
 public Deck(bool demoMode,string diagnosticsDirectory=null) {
  dataDir=diagnosticsDirectory??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"NeonDeck");
  demo=demoMode; prefs=Path.Combine(dataDir,"preferences.txt");
  Directory.CreateDirectory(dataDir);
  if(!demo)queueClient=new SpotifyQueueClient(dataDir);
  if(File.Exists(prefs)) effects=File.ReadAllText(prefs).Trim()!="quiet";
  string appearanceFile=Path.Combine(dataDir,"appearance.txt");if(File.Exists(appearanceFile))followWindows=File.ReadAllText(appearanceFile).Trim()!="retrowave";
  FormBorderStyle=FormBorderStyle.None; ShowInTaskbar=false; DoubleBuffered=true;
  BackColor=Color.FromArgb(17,9,34); Text="Neon Deck"; ClientSize=new Size(350,42); AutoScaleMode=AutoScaleMode.None;
  StartPosition=FormStartPosition.Manual;var workArea=Screen.PrimaryScreen.WorkingArea;Location=new Point(workArea.Right-Width-12,workArea.Bottom-Height-6);TopMost=true;
  AccessibleName="Neon Deck Spotify taskbar player";
  ContextMenuStrip=BuildMenu(); tray.Icon=SystemIcons.Application; tray.Text="Neon Deck — Spotify controls";
  ApplyAppearance();
  tray.ContextMenuStrip=ContextMenuStrip; tray.Visible=!demo;
  tray.DoubleClick+=(s,e)=>OpenSpotify();
  animation.Interval=50; animation.Tick+=(s,e)=>{ if(effects&&playing) phase+=.055; if(playing)Invalidate();RenderSurface(); }; animation.Start();
  poll.Interval=1200; poll.Tick+=async(s,e)=>await RefreshMedia();
  placement.Interval=1000; placement.Tick+=async(s,e)=>await PlaceAsync();
  queueTimer.Interval=3000;queueTimer.Tick+=async(s,e)=>await RefreshQueue(false);
  MouseMove+=(s,e)=> { int n=Hit(e.Location); if(n!=hover) {hover=n; Cursor=n>=0?Cursors.Hand:Cursors.Default; tips.SetToolTip(this,n==0?"Open Spotify":n==1?"Previous track":n==2?"Play / pause":n==3?"Next track":n==4?"Seek":n==5?"Show upcoming songs":"Right-click for options"); Invalidate();} };
  MouseLeave+=(s,e)=>{hover=-1;Invalidate();};
  MouseClick+=async(s,e)=>{if(e.Button!=MouseButtons.Left)return; int n=Hit(e.Location); if(n==0)OpenSpotify();else if(n>=1&&n<=3)await Control(n);else if(n==4)await Seek(e.X);else if(n==5)ToggleQueue();};
  Shown+=(s,e)=> {
   if(demo){title="Nightcall";artist="KAVINSKY";playing=true;progress=.38;return;}
   if(started)return;started=true;
   Status("Visible; starting Windows media connection");placement.Start();poll.Start();queueTimer.Start();
   BeginInvoke(new Action(async()=>await PlaceAsync()));
   BeginInvoke(new Action(async()=>await RefreshMedia()));
   BeginInvoke(new Action(async()=>await RefreshQueue(false)));
  };
  FormClosed+=(s,e)=>{lifetime.Cancel();if(queueWindow!=null&&!queueWindow.IsDisposed)queueWindow.Close();if(queueClient!=null)queueClient.Dispose();queueTimer.Dispose();tray.Visible=false;tray.Dispose();tips.Dispose(); animation.Dispose();poll.Dispose();placement.Dispose();if(art!=null)art.Dispose();};
 }
 protected override bool ShowWithoutActivation {get{return true;}}
 protected override CreateParams CreateParams {get {var p=base.CreateParams;p.ExStyle|=0x08000080;if(!layerFallback)p.ExStyle|=0x00080000;return p;}}
 protected override void WndProc(ref Message m) {if(m.Msg==0x21){m.Result=new IntPtr(3);return;}base.WndProc(ref m);if(WindowsAppearance.ThemeMessage(m.Msg)&&ContextMenuStrip!=null&&!IsDisposed)ApplyAppearance();}
 void ApplyAppearance(){appearance=WindowsAppearance.Read(true);BackColor=NativeLook?appearance.Background:Color.FromArgb(17,9,34);if(ContextMenuStrip!=null){ContextMenuStrip.Renderer=new ToolStripProfessionalRenderer(new WindowsMenuColors());ContextMenuStrip.ForeColor=appearance.Text;foreach(ToolStripItem item in ContextMenuStrip.Items)item.ForeColor=appearance.Text;}WindowsAppearance.ApplyFrame(this,true);Invalidate();RenderSurface();}
 void RenderSurface(){if(demo||layerFallback||renderingLayer||IsDisposed||!IsHandleCreated||!Visible)return;renderingLayer=true;try{if(!WindowLayer.Paint(this,g=>Draw(g,ClientRectangle))){layerFallback=true;RecreateHandle();Invalidate();}}catch(Exception ex){Log(ex);layerFallback=true;RecreateHandle();Invalidate();}finally{renderingLayer=false;}}
 void Status(string text){try{File.WriteAllText(Path.Combine(dataDir,"status.txt"),DateTime.Now.ToString("s")+" "+text);}catch{}}
 void Log(Exception ex) {try{if(lastError==ex.Message)return;lastError=ex.Message;string path=Path.Combine(dataDir,"errors.log");if(File.Exists(path)&&new FileInfo(path).Length>1048576)File.WriteAllText(path,"");File.AppendAllText(path,DateTime.Now.ToString("s")+" "+ex.ToString()+Environment.NewLine);}catch{}}
 ContextMenuStrip BuildMenu() {
  var menu=new ContextMenuStrip();menu.ShowImageMargin=false;
  menu.Items.Add("Open Spotify",null,(s,e)=>OpenSpotify());
  menu.Items.Add("Show upcoming songs",null,(s,e)=>ToggleQueue());
  menu.Items.Add("Connect Spotify queue...",null,(s,e)=>ConnectQueue());
  menu.Items.Add("Disconnect Spotify queue",null,async(s,e)=>{if(queueClient==null)return;await queueClient.DisconnectAsync();queueSnapshot=null;queueMessage="Connect Spotify for upcoming songs";queueStale=false;UpdateQueueView();});
  var nativeStyle=new ToolStripMenuItem("Follow Windows appearance"){Checked=followWindows,CheckOnClick=true};nativeStyle.CheckedChanged+=(s,e)=>{followWindows=nativeStyle.Checked;File.WriteAllText(Path.Combine(dataDir,"appearance.txt"),followWindows?"windows":"retrowave");ApplyAppearance();};menu.Items.Add(nativeStyle);
  var fx=new ToolStripMenuItem("Retrowave animation"){Checked=effects,CheckOnClick=true};
  fx.CheckedChanged+=(s,e)=>{effects=fx.Checked;File.WriteAllText(prefs,effects?"effects":"quiet");Invalidate();};menu.Items.Add(fx);
  var startupPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup),"NeonDeck.lnk");
  startWithWindows=File.Exists(startupPath);
  var startup=new ToolStripMenuItem("Start with Windows"){Checked=startWithWindows,CheckOnClick=true};
  startup.CheckedChanged+=(s,e)=>{try{if(startup.Checked){Type t=Type.GetTypeFromProgID("WScript.Shell");dynamic shell=Activator.CreateInstance(t);dynamic link=shell.CreateShortcut(startupPath);link.TargetPath=Application.ExecutablePath;link.WorkingDirectory=Application.StartupPath;link.Description="Neon Deck Spotify taskbar player";link.Save();Marshal.FinalReleaseComObject(link);Marshal.FinalReleaseComObject(shell);}else if(File.Exists(startupPath))File.Delete(startupPath);}catch(Exception ex){Log(ex);MessageBox.Show("Couldn't change startup: "+ex.Message,"Neon Deck");}};menu.Items.Add(startup);
  menu.Items.Add("Reposition over taskbar",null,async(s,e)=>await PlaceAsync());
  menu.Items.Add("Reconnect to media",null,async(s,e)=>{manager=null;await RefreshMedia();});
  menu.Items.Add("About",null,(s,e)=>MessageBox.Show("Neon Deck 0.4\nA Windows Spotify controller.\n\nFollows Windows taskbar appearance and accent.\nTurn off Follow Windows appearance for the neon theme.\n\nAlbum art opens Spotify. The bottom line seeks.\nClick Up next or the list button for upcoming songs.\nThe queue uses a one-time Spotify connection.\nPlayback buttons work without that connection.","Neon Deck"));
  menu.Items.Add(new ToolStripSeparator());menu.Items.Add("Exit",null,(s,e)=>Close());return menu;
 }
 void OpenSpotify(){try{Process.Start(new ProcessStartInfo("spotify:"){UseShellExecute=true});}catch{Process.Start(new ProcessStartInfo("https://open.spotify.com"){UseShellExecute=true});}}
 async void ConnectQueue(){
  if(queueClient==null||connectingQueue||IsDisposed)return;connectingQueue=true;
  try{if(queueWindow!=null&&!queueWindow.IsDisposed)queueWindow.Close();using(var dialog=new SpotifySetupWindow(queueClient)){if(dialog.ShowDialog(this)==DialogResult.OK&&!IsDisposed){queueSnapshot=null;nextQueueRequest=DateTime.MinValue;await RefreshQueue(true);if(!IsDisposed)ToggleQueue();}}}
  finally{connectingQueue=false;}
 }
 void ToggleQueue(){
  if(demo||IsDisposed)return;
  if(queueWindow!=null&&!queueWindow.IsDisposed){queueWindow.Close();return;}
  queueWindow=new QueueWindow(ConnectQueue,()=>RefreshQueue(true));
  var area=Screen.FromControl(this).WorkingArea;
  queueWindow.Location=new Point(Math.Max(area.Left+4,Math.Min(area.Right-queueWindow.Width-4,Right-queueWindow.Width)),Math.Max(area.Top+4,Top-queueWindow.Height-8));
  queueWindow.FormClosed+=(s,e)=>{queueWindow=null;};
  queueWindow.UpdateQueue(queueSnapshot,queueMessage,queueClient!=null&&queueClient.Connected,queueStale);
  queueWindow.Show(this);
 }
 async Task RefreshQueue(bool force){
  if(demo||IsDisposed||queueClient==null||queueBusy)return;
  if(!queueClient.Connected){queueMessage="Connect Spotify for upcoming songs";UpdateQueueView();return;}
  if(DateTime.UtcNow<queueClient.RetryAfterUtc||DateTime.UtcNow<lastQueueAttempt.AddSeconds(5)||(!force&&DateTime.UtcNow<nextQueueRequest))return;
  queueBusy=true;lastQueueAttempt=DateTime.UtcNow;nextQueueRequest=DateTime.UtcNow.AddSeconds(30);
  try{var snapshot=await queueClient.GetQueueAsync(lifetime.Token);if(IsDisposed)return;queueSnapshot=snapshot;
   queueStale=session!=null&&snapshot.Current!=null&&!String.Equals(title,snapshot.Current.Name,StringComparison.OrdinalIgnoreCase);
   queueMessage=queueStale?"Account queue differs from desktop playback.":"Updated "+DateTime.Now.ToString("h:mm tt");
  }catch(OperationCanceledException){}catch(Exception ex){queueStale=queueSnapshot!=null;queueMessage=ex is InvalidOperationException?ex.Message:"Queue unavailable. Check your connection or reconnect Spotify.";}
  finally{queueBusy=false;if(!IsDisposed)UpdateQueueView();}
 }
 void UpdateQueueView(){if(IsDisposed)return;Invalidate();if(queueWindow!=null&&!queueWindow.IsDisposed)queueWindow.UpdateQueue(queueSnapshot,queueMessage,queueClient!=null&&queueClient.Connected,queueStale);}
 string UpcomingText(){if(queueSnapshot==null)return queueClient!=null&&queueClient.Connected?"Up next: loading / reconnect":"Up next: connect Spotify";if(queueStale)return "Up next: refresh unavailable";if(queueSnapshot.Tracks.Count==0)return "Up next: queue is empty";return "Next: "+queueSnapshot.Tracks[0].Name;}
 static async Task<T> Win<T>(Windows.Foundation.IAsyncOperation<T> operation){try{var until=DateTime.UtcNow.AddSeconds(8);while(operation.Status==Windows.Foundation.AsyncStatus.Started){if(DateTime.UtcNow>until){operation.Cancel();throw new TimeoutException("Windows media request timed out");}await Task.Delay(35);}return operation.GetResults();}finally{operation.Close();}}
 async Task Control(int n){try{if(session==null){OpenSpotify();return;}bool ok=false;if(n==1&&canPrevious)ok=await Win(session.TrySkipPreviousAsync());if(n==2&&canToggle){var controls=session.GetPlaybackInfo().Controls;if(controls.IsPlayPauseToggleEnabled)ok=await Win(session.TryTogglePlayPauseAsync());else if(playing&&controls.IsPauseEnabled)ok=await Win(session.TryPauseAsync());else if(!playing&&controls.IsPlayEnabled)ok=await Win(session.TryPlayAsync());}if(n==3&&canNext)ok=await Win(session.TrySkipNextAsync());if(!ok){artist="Control unavailable in Spotify";Invalidate();}await RefreshMedia();}catch(Exception ex){Log(ex);}}
 async Task Seek(int x){try{if(session!=null&&canSeek&&duration.Ticks>0){double f=Math.Max(0,Math.Min(1,(x-6*scale)/(Width-12*scale)));await Win(session.TryChangePlaybackPositionAsync(start.Ticks+(long)(duration.Ticks*f)));await RefreshMedia();}}catch(Exception ex){Log(ex);}}
 async Task RefreshMedia(){
  if(busy||demo||IsDisposed)return;busy=true;
  try {
   if(manager==null)manager=await Win(GlobalSystemMediaTransportControlsSessionManager.RequestAsync());
   var found=manager.GetSessions().FirstOrDefault(x=>x.SourceAppUserModelId.IndexOf("spotify",StringComparison.OrdinalIgnoreCase)>=0);
   if(IsDisposed)return;
   if(found==null){session=null;playing=false;canPrevious=canNext=canToggle=canSeek=false;title="Open Spotify";artist="NEON DECK / READY";identity="";progress=0;duration=TimeSpan.Zero;if(art!=null){art.Dispose();art=null;}return;}
   session=found;
   var metadata=await Win(found.TryGetMediaPropertiesAsync());
   if(IsDisposed)return;
   var info=found.GetPlaybackInfo();playing=info.PlaybackStatus==GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
   canPrevious=info.Controls.IsPreviousEnabled;canNext=info.Controls.IsNextEnabled;canToggle=info.Controls.IsPlayPauseToggleEnabled||(playing?info.Controls.IsPauseEnabled:info.Controls.IsPlayEnabled);canSeek=info.Controls.IsPlaybackPositionEnabled;
   var timeline=found.GetTimelineProperties();start=timeline.StartTime;position=timeline.Position-start;duration=timeline.EndTime-start;sampled=DateTime.UtcNow;
   title=String.IsNullOrWhiteSpace(metadata.Title)?"Spotify":metadata.Title;artist=String.IsNullOrWhiteSpace(metadata.Artist)?"SPOTIFY":metadata.Artist;
   string key=found.SourceAppUserModelId+"|"+title+"|"+artist+"|"+metadata.AlbumTitle;
   // Retry missing artwork; retain the previous image only until the next track is known.
   if(key!=identity){if(art!=null){art.Dispose();art=null;}identity=key;nextArtworkAttempt=DateTime.MinValue;if(queueClient!=null&&queueClient.Connected)nextQueueRequest=DateTime.UtcNow.AddSeconds(2);}
   // Render metadata immediately; artwork failure must not disable controls.
   Invalidate();
   if(art==null&&DateTime.UtcNow>=nextArtworkAttempt){nextArtworkAttempt=DateTime.UtcNow.AddSeconds(15);
    try{if(metadata.Thumbnail!=null){using(var stream=await Win(metadata.Thumbnail.OpenReadAsync())){if(stream.Size>0&&stream.Size<=8388608){using(var reader=new DataReader(stream.GetInputStreamAt(0))){uint length=(uint)stream.Size;uint read=await Win<uint>(reader.LoadAsync(length));if(read==length&&!IsDisposed){var bytes=new byte[length];reader.ReadBytes(bytes);using(var net=new MemoryStream(bytes))using(var temp=Image.FromStream(net)){art=new Bitmap(temp);}}}}}}}catch(Exception ex){Log(ex);}
   }
   if(duration.Ticks>0)progress=Math.Max(0,Math.Min(1,(double)position.Ticks/duration.Ticks));
  }catch(Exception ex){Log(ex);if(session==null){title="Spotify connection unavailable";artist="Right-click > Reconnect to media";}}
  finally{busy=false;if(!IsDisposed){Status(placementState+"; Spotify session="+(session!=null)+"; artwork="+(art!=null));Invalidate();}}
 }
 // The player remains a normal top-level tool window. Shell accessibility is
 // read on a background thread solely to find unused taskbar space.
 async Task PlaceAsync(){
  if(moving||demo||IsDisposed)return;moving=true;
  try{
   IntPtr bar=Native.FindWindow("Shell_TrayWnd",null);if(bar==IntPtr.Zero){PlaceWithoutTaskbar();return;}
   Native.Rect r;if(!Native.GetWindowRect(bar,out r))return;
   var screen=Screen.FromHandle(bar);
   if(IsFullscreen(screen.Bounds)||!Native.IsWindowVisible(bar)||Rectangle.Intersect(screen.Bounds,Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom)).Height<(r.Bottom-r.Top)/2){Hide();if(queueWindow!=null&&!queueWindow.IsDisposed)queueWindow.Close();placementState="Hidden for fullscreen or taskbar auto-hide";return;}
   uint dpi=Native.GetDpiForWindow(bar);scale=(dpi>0?dpi:96)/96f;
   int barWidth=r.Right-r.Left, barHeight=r.Bottom-r.Top;
   if(barWidth<barHeight){PlaceWithoutTaskbar();return;}
   if(gapProbe==null){gapProbeBounds=r;gapProbe=Task.Run(()=>FindGaps(bar,r));}
   // Do not accumulate probes if a shell accessibility provider hangs.
   var completed=await Task.WhenAny(gapProbe,Task.Delay(300));
   if(IsDisposed)return;
   if(completed!=gapProbe){if(placementState=="Starting"||!Visible)PlaceFallback(r,(int)(370*scale),(int)(42*scale));placementState="Taskbar scan pending; player remains visible";return;}
   var gaps=await gapProbe;gapProbe=null;
   if(!gapProbeBounds.Equals(r)){PlaceFallback(r,(int)(370*scale),(int)(42*scale));return;}
   int min=(int)(235*scale),max=(int)(370*scale);var gap=TaskbarLayout.SelectGap(gaps,min);
   int height=Math.Max(28,Math.Min((int)(42*scale),barHeight-6));
   if(gap!=null){int width=Math.Min(max,gap.Item2-gap.Item1);int x=r.Left+gap.Item2-width;
    SetOverlay(new Rectangle(x,r.Top+(barHeight-height)/2,width,height));
    placementState="Overlay over free taskbar space";
   }else PlaceFallback(r,max,height);
   Invalidate();
  }catch(Exception ex){gapProbe=null;Log(ex);PlaceWithoutTaskbar();}finally{moving=false;}
 }
 void SetOverlay(Rectangle bounds){if(IsDisposed)return;Bounds=bounds;if(!Visible)Show();Native.SetWindowPos(Handle,new IntPtr(-1),bounds.X,bounds.Y,bounds.Width,bounds.Height,0x0050);RenderSurface();}
 void PlaceWithoutTaskbar(){var area=Screen.PrimaryScreen.WorkingArea;int width=Math.Min((int)(370*scale),area.Width-16),height=(int)(42*scale);SetOverlay(new Rectangle(area.Right-width-8,area.Bottom-height-6,width,height));placementState="Visible above workspace edge";}
 void PlaceFallback(Native.Rect r,int w,int h){SetOverlay(new Rectangle(r.Right-w-12,r.Top-h-6,w,h));placementState="Visible above taskbar; no safe gap";}
 bool IsFullscreen(Rectangle screen){IntPtr foreground=Native.GetForegroundWindow();if(foreground==IntPtr.Zero||foreground==Handle)return false;var name=new System.Text.StringBuilder(128);Native.GetClassName(foreground,name,128);if(new[]{"Progman","WorkerW","Shell_TrayWnd"}.Contains(name.ToString()))return false;Native.Rect f;if(!Native.GetWindowRect(foreground,out f))return false;return f.Left<=screen.Left&&f.Top<=screen.Top&&f.Right>=screen.Right&&f.Bottom>=screen.Bottom;}
 static List<Tuple<int,int>> FindGaps(IntPtr bar,Native.Rect rect){
  var occupied=new List<Tuple<int,int>>();var root=AutomationElement.FromHandle(bar);
  var nodes=root.FindAll(TreeScope.Descendants,Condition.TrueCondition);
  for(int i=0;i<nodes.Count;i++){try{var el=nodes[i];var c=el.Current;var b=c.BoundingRectangle;if(c.IsOffscreen||b.IsEmpty||b.Width<4||b.Height<4||b.Width>=rect.Right-rect.Left-12)continue;
    string cls=c.ClassName??"",id=c.AutomationId??"";
    bool block=c.ControlType==ControlType.Button||c.ControlType==ControlType.CheckBox||c.ControlType==ControlType.ListItem||cls.IndexOf("SystemTray",StringComparison.OrdinalIgnoreCase)>=0||id.IndexOf("SystemTray",StringComparison.OrdinalIgnoreCase)>=0;
    if(!block||b.Bottom<=rect.Top||b.Top>=rect.Bottom)continue;
    int left=Math.Max(0,(int)b.Left-rect.Left-6),right=Math.Min(rect.Right-rect.Left,(int)b.Right-rect.Left+6);if(right>left)occupied.Add(Tuple.Create(left,right));
   }catch{}}
  // Fail closed when no shell controls can be identified.
  if(occupied.Count==0)return new List<Tuple<int,int>>();
  return TaskbarLayout.FreeGaps(rect.Right-rect.Left,occupied,8);
 }
 RectangleF ButtonRect(int n){float s=Math.Min(scale,Height/42f),size=28*s;return new RectangleF(Width-(4-n)*32*s-32*s,(Height-size)/2,size,size);}
 RectangleF QueueRect(){float s=Math.Min(scale,Height/42f);return new RectangleF(Width-28*s,(Height-24*s)/2,24*s,24*s);}
 int Hit(Point p){if(p.Y>=Height-5)return 4;if(QueueRect().Contains(p))return 5;if(p.X<Height+3)return 0;for(int n=1;n<=3;n++)if(ButtonRect(n).Contains(p))return n;if(p.X<ButtonRect(1).Left&&p.Y>=Height*.62)return 5;return -1;}
 static GraphicsPath Round(RectangleF r,float radius){var p=new GraphicsPath();float d=radius*2;p.AddArc(r.X,r.Y,d,d,180,90);p.AddArc(r.Right-d,r.Y,d,d,270,90);p.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);p.AddArc(r.X,r.Bottom-d,d,d,90,90);p.CloseFigure();return p;}
 protected override void OnPaint(PaintEventArgs e){base.OnPaint(e);if(demo||layerFallback)Draw(e.Graphics,ClientRectangle);else RenderSurface();}
 public void Draw(Graphics g,Rectangle bounds){
  g.SmoothingMode=SmoothingMode.AntiAlias;g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
  float w=bounds.Width,h=bounds.Height,s=Math.Min(scale,h/42f);var bg=new RectangleF(.5f,.5f,w-1,h-1);
  if(NativeLook){g.Clear(demo||layerFallback?appearance.Background:Color.FromArgb(1,appearance.Background));}
  else using(var path=Round(bg,7*s)){using(var gradient=new LinearGradientBrush(bg,Color.FromArgb(29,13,49),Color.FromArgb(12,18,36),0f))g.FillPath(gradient,path);
   var saved=g.Save();g.SetClip(path);
   if(effects){using(var pen=new Pen(Color.FromArgb(22,255,71,177),.7f)){float offset=playing?(float)(phase*9%18):0;for(float x=-h;x<w+h;x+=18*s)g.DrawLine(pen,x+offset,h,x+30*s+offset,h*.43f);for(float y=h*.5f;y<h;y+=7*s)g.DrawLine(pen,0,y,w,y);}}
   g.Restore(saved);using(var border=new Pen(Color.FromArgb(110,150,74,216),1))g.DrawPath(border,path);
  }
  var a=new RectangleF(5*s,5*s,h-10*s,h-10*s);
  using(var clip=Round(a,4*s)){var st=g.Save();g.SetClip(clip);if(art!=null)g.DrawImage(art,a);else DrawSun(g,a);g.Restore(st);using(var p=new Pen(Cyan,.8f))g.DrawPath(p,clip);}
  float textX=h+3*s,textRight=ButtonRect(1).Left-8*s;
  if(textRight-textX>12){using(var format=new StringFormat(StringFormat.GenericTypographic)){format.FormatFlags=StringFormatFlags.NoWrap;format.Trimming=StringTrimming.EllipsisCharacter;
   using(var font=new Font("Segoe UI",10.6f*s,NativeLook?FontStyle.Regular:FontStyle.Bold,GraphicsUnit.Pixel))using(var brush=new SolidBrush(NativeLook?appearance.Text:Color.FromArgb(245,235,255)))g.DrawString(title,font,brush,new RectangleF(textX,2*s,textRight-textX,14*s),format);
   string timing="";if(duration.TotalSeconds>0){var elapsed=position+TimeSpan.FromSeconds(playing?(DateTime.UtcNow-sampled).TotalSeconds:0);if(elapsed>duration)elapsed=duration;timing=elapsed.ToString(@"m\:ss")+" / "+duration.ToString(@"m\:ss");}
   bool showTime=timing.Length>0&&textRight-textX>125*s;
   using(var font=new Font("Segoe UI",8.5f*s,FontStyle.Regular,GraphicsUnit.Pixel))using(var brush=new SolidBrush(NativeLook?appearance.Muted:Color.FromArgb(153,199,218))){g.DrawString(artist,font,brush,new RectangleF(textX,15*s,textRight-textX-(showTime?76*s:0),11*s),format);if(showTime){using(var rightFormat=new StringFormat(format)){rightFormat.Alignment=StringAlignment.Far;g.DrawString(timing,font,brush,new RectangleF(textRight-76*s,15*s,76*s,11*s),rightFormat);}}}
   using(var font=new Font("Segoe UI",8.5f*s,FontStyle.Regular,GraphicsUnit.Pixel))using(var brush=new SolidBrush(queueStale?(NativeLook?appearance.Muted:Color.FromArgb(180,155,180)):Cyan))g.DrawString(UpcomingText(),font,brush,new RectangleF(textX,27*s,textRight-textX,11*s),format);}
  }
  {var b=QueueRect();if(hover==5)using(var brush=new SolidBrush(Color.FromArgb(35,Cyan)))g.FillEllipse(brush,b);using(var pen=new Pen(Cyan,1.2f*s)){for(int i=0;i<3;i++){float y=b.Y+7*s+i*4*s;g.DrawLine(pen,b.X+9*s,y,b.X+18*s,y);g.DrawLine(pen,b.X+5*s,y,b.X+6*s,y);}}}
  for(int n=1;n<=3;n++){var b=ButtonRect(n);bool enabled=session==null||n==1&&canPrevious||n==2&&canToggle||n==3&&canNext;if(demo)enabled=true;
   if(n==2||hover==n){using(var brush=new SolidBrush(Color.FromArgb(hover==n?85:40,n==2?Pink:Cyan)))g.FillEllipse(brush,b);}
   Color color=enabled?(NativeLook?appearance.Text:n==2?Pink:Cyan):(NativeLook?appearance.Muted:Color.FromArgb(90,120,120,150));using(var brush=new SolidBrush(color)){float cx=b.X+b.Width/2,cy=b.Y+b.Height/2;
    if(n==2){if(playing){g.FillRectangle(brush,cx-4*s,cy-5*s,2.5f*s,10*s);g.FillRectangle(brush,cx+1.5f*s,cy-5*s,2.5f*s,10*s);}else g.FillPolygon(brush,new[]{new PointF(cx-3*s,cy-6*s),new PointF(cx+6*s,cy),new PointF(cx-3*s,cy+6*s)});}
    else{float dir=n==1?-1:1;g.FillPolygon(brush,new[]{new PointF(cx+dir*4*s,cy),new PointF(cx-dir*3*s,cy-5*s),new PointF(cx-dir*3*s,cy+5*s)});g.FillRectangle(brush,cx+dir*5*s-(dir<0?1.5f*s:0),cy-5*s,1.5f*s,10*s);}
   }
  }
  double fraction=progress;if(!demo&&duration.TotalSeconds>0){double secs=position.TotalSeconds+(playing?(DateTime.UtcNow-sampled).TotalSeconds:0);fraction=Math.Max(0,Math.Min(1,secs/duration.TotalSeconds));}
  using(var pen=new Pen(NativeLook?Color.FromArgb(35,appearance.Text):Color.FromArgb(43,255,255,255),2*s))g.DrawLine(pen,7*s,h-3*s,w-7*s,h-3*s);
  if(fraction>0)using(var brush=new LinearGradientBrush(new PointF(6*s,0),new PointF(w-6*s,0),Cyan,Pink))using(var pen=new Pen(brush,2*s))g.DrawLine(pen,7*s,h-3*s,7*s+(w-14*s)*(float)fraction,h-3*s);
 }
 void DrawSun(Graphics g,RectangleF r){using(var b=new LinearGradientBrush(r,Color.FromArgb(255,168,76),Pink,90))g.FillEllipse(b,r.X+3,r.Y+2,r.Width-6,r.Height-4);using(var p=new Pen(BackColor,2))for(float y=r.Y+r.Height*.5f;y<r.Bottom;y+=4)g.DrawLine(p,r.X,y,r.Right,y);}
 public void RenderPreview(string file,int width=370,float dpiScale=1){scale=dpiScale;ClientSize=new Size(width,(int)(42*scale));title="Moog City 2";artist="C418";playing=false;position=TimeSpan.FromSeconds(98);duration=TimeSpan.FromSeconds(258);progress=.38;queueSnapshot=new QueueSnapshot();queueSnapshot.Tracks.Add(new QueueTrack{Name="Sweden",Artist="C418"});using(var bitmap=new Bitmap(width*2,Height*2)){using(var g=Graphics.FromImage(bitmap)){g.ScaleTransform(2,2);Draw(g,ClientRectangle);}bitmap.Save(file,System.Drawing.Imaging.ImageFormat.Png);}}
}
static class Program {
 [STAThread] static void Main(string[] args){
  try{Native.SetProcessDpiAwarenessContext(new IntPtr(-4));}catch{}
  Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
  bool preview=args.Length>1&&args[0]=="--render";
  if(preview){using(var app=new Deck(true))app.RenderPreview(args[1],args.Length>2?int.Parse(args[2]):370,args.Length>3?float.Parse(args[3],System.Globalization.CultureInfo.InvariantCulture):1);return;}
  if(args.Length>1&&args[0]=="--render-queue"){
   using(var panel=new QueueWindow(()=>{},()=>Task.FromResult(0))){var sample=new QueueSnapshot{Current=new QueueTrack{Name="Moog City 2",Artist="C418"}};foreach(var name in new[]{"Sweden","Wet Hands","Subwoofer Lullaby","Minecraft","Haggstrom"})sample.Tracks.Add(new QueueTrack{Name=name,Artist="C418",DurationMs=210000});panel.UpdateQueue(sample,"Illustrative queue preview",true,false);panel.Location=new Point(-30000,-30000);panel.Show();using(var image=new Bitmap(panel.Width,panel.Height)){panel.DrawToBitmap(image,panel.ClientRectangle);image.Save(args[1],System.Drawing.Imaging.ImageFormat.Png);}panel.Close();}return;
  }
  if(args.Length>1&&args[0]=="--smoke-test"){
   string resultPath=Path.GetFullPath(args[1]);
   using(var app=new Deck(false,Path.Combine(Path.GetDirectoryName(resultPath),"smoke-diagnostics")))using(var timer=new System.Windows.Forms.Timer()){
    timer.Interval=4000;timer.Tick+=(s,e)=>{timer.Stop();bool ok=app.TopLevel&&app.Visible&&app.Width>=200&&app.Height>=28;File.WriteAllText(resultPath,"Passed="+ok+"; TopLevel="+app.TopLevel+"; Visible="+app.Visible+"; Bounds="+app.Bounds.ToString());app.Close();if(!ok)Environment.ExitCode=1;};timer.Start();Application.Run(app);
   }return;
  }
  bool created;using(var mutex=new Mutex(true,"Local\\NeonDeck.Player",out created)){if(!created){
   // A relaunch replaces the existing panel gracefully, including an embedded
   // instance which has no top-level window and cannot be found by Alt+Tab.
   Native.EnumProc closeOld=(h,p)=>{var text=new System.Text.StringBuilder(128);Native.GetWindowText(h,text,128);if(text.ToString()=="Neon Deck"){uint pid;Native.GetWindowThreadProcessId(h,out pid);try{if(Process.GetProcessById((int)pid).ProcessName=="NeonDeck")Native.PostMessage(h,0x0010,IntPtr.Zero,IntPtr.Zero);}catch{}}return true;};
   Native.EnumWindows(closeOld,IntPtr.Zero);var bar=Native.FindWindow("Shell_TrayWnd",null);if(bar!=IntPtr.Zero)Native.EnumChildWindows(bar,closeOld,IntPtr.Zero);
   try{if(!mutex.WaitOne(3000))return;}catch(AbandonedMutexException){}
  }
   try{Application.Run(new Deck(false));}catch(Exception ex){MessageBox.Show(ex.Message,"Neon Deck couldn't start");}
  }
 }
}
}
