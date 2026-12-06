using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace NeonDeck {
static class QueueTheme {
 public static Color Background{get{return WindowsAppearance.Read().Background;}}
 public static Color Panel{get{return WindowsAppearance.Read().Surface;}}
 public static Color Text{get{return WindowsAppearance.Read().Text;}}
 public static Color Muted{get{return WindowsAppearance.Read().Muted;}}
 public static Color Cyan{get{return WindowsAppearance.Read().Accent;}}
 public static Button Button(string text,EventHandler click){var button=new Button{Text=text,AutoSize=true,FlatStyle=FlatStyle.Flat,BackColor=Panel,ForeColor=Text,Padding=new Padding(5,2,5,2),UseVisualStyleBackColor=false};button.FlatAppearance.BorderColor=Color.FromArgb(82,64,108);button.Click+=click;return button;}
 public static Label Label(string text,int height=25){return new Label{Text=text,ForeColor=Text,AutoSize=false,Height=height,Dock=DockStyle.Top,UseMnemonic=false,AutoEllipsis=true};}
}
sealed class SpotifySetupWindow : WindowsForm {
 readonly CancellationTokenSource cancel=new CancellationTokenSource();
 readonly Label status;
 readonly TextBox id;
 readonly Button connect;
 bool working;
 public bool ConnectedSuccessfully {get;private set;}
 public SpotifySetupWindow(SpotifyQueueClient client){
  Text="Connect Spotify queue";ClientSize=new Size(490,510);StartPosition=FormStartPosition.CenterParent;FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;MinimizeBox=false;BackColor=QueueTheme.Background;ForeColor=QueueTheme.Text;Font=new Font("Segoe UI",9);AutoScaleMode=AutoScaleMode.Dpi;
  var content=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,Padding=new Padding(18),AutoScroll=true};Controls.Add(content);
  var intro=QueueTheme.Label("Connect once to show your next five songs.",27);intro.Width=445;content.Controls.Add(intro);
  var instructions=QueueTheme.Label("1. Open Spotify for Developers and create a Web API app.\n2. Add the redirect URI below in its settings.\n3. Paste its Client ID, then authorize Spotify in your browser.",68);instructions.Width=445;instructions.ForeColor=QueueTheme.Muted;content.Controls.Add(instructions);
  var dashboard=QueueTheme.Button("Open Spotify Developer Dashboard",(s,e)=>ProcessUrl(SpotifyQueueClient.DashboardUrl));content.Controls.Add(dashboard);
  var redirectLabel=QueueTheme.Label("Redirect URI",22);redirectLabel.Width=445;redirectLabel.Margin=new Padding(3,10,3,0);content.Controls.Add(redirectLabel);
  var redirect=new TextBox{Text=SpotifyQueueClient.RedirectUri,ReadOnly=true,Width=445,BackColor=QueueTheme.Panel,ForeColor=QueueTheme.Text};content.Controls.Add(redirect);
  content.Controls.Add(QueueTheme.Button("Copy redirect URI",(s,e)=>{try{Clipboard.SetText(SpotifyQueueClient.RedirectUri);}catch{status.Text="Could not copy. Select the redirect URI and press Ctrl+C.";}}));
  var idLabel=QueueTheme.Label("Client ID (public ID; no client secret)",23);idLabel.Width=445;idLabel.Margin=new Padding(3,9,3,0);content.Controls.Add(idLabel);
  id=new TextBox{Text=client.ClientId,Width=445,MaxLength=32,BackColor=QueueTheme.Panel,ForeColor=QueueTheme.Text,AccessibleName="Spotify app Client ID"};content.Controls.Add(id);
  var actions=new FlowLayoutPanel{AutoSize=true,WrapContents=false};
  connect=QueueTheme.Button("Connect Spotify",async(s,e)=>{
   if(working)return;string value=id.Text.Trim();if(!SpotifyQueueClient.ValidClientId(value)){status.Text="Enter your app's 32-character Client ID.";return;}
   working=true;connect.Enabled=false;id.Enabled=false;status.Text="Finish authorization in the browser. This window will update when done.";
   try{await client.ConnectAsync(value,cancel.Token,new Progress<string>(message=>{if(!IsDisposed)status.Text=message;}));ConnectedSuccessfully=true;DialogResult=DialogResult.OK;Close();}
   catch(OperationCanceledException){if(!IsDisposed)status.Text="Connection cancelled or timed out. You can try again.";}
   catch(SpotifyConnectionException error){if(!IsDisposed)status.Text=error.Message;}
   catch(Exception){if(!IsDisposed)status.Text="Connection failed after authorization. Copy diagnostic to identify the step; your redirect may already be correct.";}
   finally{working=false;if(!IsDisposed){connect.Enabled=true;id.Enabled=true;}}
  });actions.Controls.Add(connect);actions.Controls.Add(QueueTheme.Button("Cancel",(s,e)=>Close()));actions.Controls.Add(QueueTheme.Button("Copy diagnostic",(s,e)=>{try{Clipboard.SetText(client.LastDiagnostic??"No connection attempt recorded yet.");}catch{}}));content.Controls.Add(actions);
  status=QueueTheme.Label("Read-only access to playback and queue. No music or library changes.",75);status.Width=445;status.ForeColor=QueueTheme.Muted;status.Tag="muted";content.Controls.Add(status);
  FormClosed+=(s,e)=>cancel.Cancel();
 }
 static void ProcessUrl(string url){try{System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url){UseShellExecute=true});}catch{MessageBox.Show("Open this address in your browser:\n"+url,"Spotify setup");}}
}
sealed class QueueWindow : WindowsForm {
 readonly FlowLayoutPanel rows;
 readonly Label status,now;
 readonly CancellationTokenSource cancel=new CancellationTokenSource();
 readonly HttpClient artwork=new HttpClient(new HttpClientHandler{AllowAutoRedirect=false}){Timeout=TimeSpan.FromSeconds(8),MaxResponseContentBufferSize=2097152};
 readonly Action connect;
 public QueueWindow(Action connectAction,Func<Task> refresh){
  connect=connectAction;Text="Up next - Neon Deck";ClientSize=new Size(390,435);FormBorderStyle=FormBorderStyle.FixedToolWindow;ShowInTaskbar=false;TopMost=true;StartPosition=FormStartPosition.Manual;BackColor=QueueTheme.Background;ForeColor=QueueTheme.Text;Font=new Font("Segoe UI",9);AutoScaleMode=AutoScaleMode.Dpi;
  var root=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(12),ColumnCount=1,RowCount=4};root.RowStyles.Add(new RowStyle(SizeType.Absolute,35));root.RowStyles.Add(new RowStyle(SizeType.Absolute,42));root.RowStyles.Add(new RowStyle(SizeType.Percent,100));root.RowStyles.Add(new RowStyle(SizeType.Absolute,42));Controls.Add(root);
  var heading=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.LeftToRight,WrapContents=false};heading.Controls.Add(new Label{Text="UP NEXT",ForeColor=QueueTheme.Cyan,Tag="accent",Width=220,Height=30,UseMnemonic=false});heading.Controls.Add(QueueTheme.Button("Refresh",async(s,e)=>{try{await refresh();}catch{}}));root.Controls.Add(heading,0,0);
  now=QueueTheme.Label("Spotify queue",38);root.Controls.Add(now,0,1);
  rows=new FlowLayoutPanel{Dock=DockStyle.Fill,FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoScroll=true};root.Controls.Add(rows,0,2);
  status=QueueTheme.Label("Connect Spotify to load upcoming songs.",40);status.ForeColor=QueueTheme.Muted;status.Tag="muted";root.Controls.Add(status,0,3);
  FormClosed+=(s,e)=>{cancel.Cancel();artwork.Dispose();};
 }
 public void UpdateQueue(QueueSnapshot snapshot,string message,bool connected,bool stale){
  if(IsDisposed)return;
  foreach(var control in rows.Controls.Cast<Control>().ToArray())control.Dispose();rows.Controls.Clear();
  status.Text=(stale?"Last fetched queue. ":"")+message;
  if(snapshot==null){now.Text="Your playback controls keep working without this connection.";var button=QueueTheme.Button(connected?"Reconnect Spotify":"Connect Spotify",(s,e)=>{Close();connect();});rows.Controls.Add(button);return;}
  now.Text=snapshot.Current==null?"No active track reported by Spotify":snapshot.Current.Name+"  -  "+snapshot.Current.Artist;
  if(snapshot.Tracks.Count==0){rows.Controls.Add(new Label{Text="No upcoming songs reported by Spotify.",ForeColor=QueueTheme.Muted,Width=345,Height=40});return;}
  foreach(var track in snapshot.Tracks){
   var row=new Panel{Width=345,Height=50,BackColor=QueueTheme.Panel,Tag="surface",Margin=new Padding(0,0,0,6)};
   var cover=new PictureBox{Bounds=new Rectangle(5,5,40,40),BackColor=Color.FromArgb(47,40,64),SizeMode=PictureBoxSizeMode.Zoom};row.Controls.Add(cover);cover.Disposed+=(s,e)=>{if(cover.Image!=null)cover.Image.Dispose();};
   row.Controls.Add(new Label{Bounds=new Rectangle(53,5,238,21),Text=track.Name,ForeColor=QueueTheme.Text,UseMnemonic=false,AutoEllipsis=true});
   row.Controls.Add(new Label{Bounds=new Rectangle(53,26,238,19),Text=track.Artist,ForeColor=QueueTheme.Muted,Tag="muted",UseMnemonic=false,AutoEllipsis=true});
   row.Controls.Add(new Label{Bounds=new Rectangle(295,15,45,22),Text=track.Duration,ForeColor=QueueTheme.Muted,Tag="muted",TextAlign=ContentAlignment.MiddleRight});rows.Controls.Add(row);
   if(SpotifyQueueClient.SafeCover(track.CoverUrl))LoadCover(cover,track.CoverUrl);
  }
  WindowsAppearance.Apply(this);
 }
 async void LoadCover(PictureBox view,string url){try{using(var response=await artwork.GetAsync(url,cancel.Token)){if(!response.IsSuccessStatusCode)return;var bytes=await response.Content.ReadAsByteArrayAsync();if(bytes.Length>2097152)return;using(var stream=new MemoryStream(bytes))using(var image=Image.FromStream(stream)){if(view.IsDisposed||cancel.IsCancellationRequested)return;view.Image=new Bitmap(image);}}}catch{}}
}
}
