using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using System.Web.Script.Serialization;

namespace NeonDeck {
sealed class SpotifyConnectionException : InvalidOperationException {
 public readonly string Code;
 public SpotifyConnectionException(string code,string message):base(message){Code=code;}
}
sealed class QueueTrack {
 public string Name="", Artist="", Album="", CoverUrl="";
 public int DurationMs;
 public string Duration {get {return TimeSpan.FromMilliseconds(Math.Max(0,DurationMs)).ToString(DurationMs>=3600000?@"h\:mm\:ss":@"m\:ss");}}
}
sealed class QueueSnapshot {
 public QueueTrack Current;
 public List<QueueTrack> Tracks=new List<QueueTrack>();
 public DateTime UpdatedUtc=DateTime.UtcNow;
}
sealed class SpotifyQueueClient : IDisposable {
 public const string RedirectUri="http://127.0.0.1:58749/callback";
 public const string DashboardUrl="https://developer.spotify.com/dashboard";
 const string Scopes="user-read-currently-playing user-read-playback-state";
 readonly HttpClient http;
 readonly string configPath;
 readonly SemaphoreSlim gate=new SemaphoreSlim(1,1);
 readonly JavaScriptSerializer json=new JavaScriptSerializer{MaxJsonLength=1048576};
 string clientId="",refreshToken="",accessToken="",setupClientId="";
 DateTime expires=DateTime.MinValue;
 public DateTime RetryAfterUtc {get;private set;}
 public bool Connected {get{return !String.IsNullOrEmpty(refreshToken);}}
 public string ClientId {get{return setupClientId.Length>0?setupClientId:clientId;}}
 public string LastDiagnostic {get;private set;}
 public SpotifyQueueClient(string directory,HttpMessageHandler handler=null){
  AppContext.SetSwitch("Switch.System.Net.DontEnableSchUseStrongCrypto",false);
  AppContext.SetSwitch("Switch.System.Net.DontEnableSystemDefaultTlsVersions",false);
  ServicePointManager.SecurityProtocol=SecurityProtocolType.SystemDefault;
  Directory.CreateDirectory(directory);configPath=Path.Combine(directory,"spotify-connection.json");
  http=handler==null?new HttpClient(new HttpClientHandler{AllowAutoRedirect=false}):new HttpClient(handler);
  http.Timeout=TimeSpan.FromSeconds(15);http.MaxResponseContentBufferSize=1048576;
  if(File.Exists(configPath))try{var saved=Object(json.DeserializeObject(File.ReadAllText(configPath)));clientId=Text(saved,"client_id");string encrypted=Text(saved,"protected_refresh_token");if(encrypted.Length>0)refreshToken=Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(encrypted),null,DataProtectionScope.CurrentUser));}catch{refreshToken="";}
  string setupPath=Path.Combine(directory,"spotify-client-id.txt");if(File.Exists(setupPath))try{string value=File.ReadAllText(setupPath).Trim();if(ValidClientId(value))setupClientId=value;}catch{}
 }
 public static string Challenge(string verifier){using(var sha=SHA256.Create())return Base64Url(sha.ComputeHash(Encoding.ASCII.GetBytes(verifier)));}
 static string Base64Url(byte[] bytes){return Convert.ToBase64String(bytes).TrimEnd('=').Replace('+','-').Replace('/','_');}
 static string RandomSecret(){var bytes=new byte[32];using(var rng=RandomNumberGenerator.Create())rng.GetBytes(bytes);return Base64Url(bytes);}
 public static bool SameState(string a,string b){if(a==null||b==null||a.Length!=b.Length||a.Length<16)return false;int diff=0;for(int i=0;i<a.Length;i++)diff|=a[i]^b[i];return diff==0;}
 public static string ReadCallback(string target,string expectedState){
  if(String.IsNullOrEmpty(target)||!target.StartsWith("/callback?",StringComparison.Ordinal))throw new InvalidOperationException("Unexpected sign-in callback path.");
  var values=HttpUtility.ParseQueryString(target.Substring(target.IndexOf('?')+1));
  if(!SameState(values["state"],expectedState))throw new InvalidOperationException("Sign-in verification failed. Start Connect again.");
  if(!String.IsNullOrEmpty(values["error"]))throw new OperationCanceledException("Spotify authorization was declined.");
  string code=values["code"];if(String.IsNullOrWhiteSpace(code)||code.Length>2048)throw new InvalidOperationException("Spotify did not return an authorization code.");return code;
 }
 public static bool ValidClientId(string value){return Regex.IsMatch(value??"",@"\A[0-9a-fA-F]{32}\z");}
 public async Task ConnectAsync(string id,CancellationToken cancellation,IProgress<string> progress=null){
  if(!ValidClientId(id))throw new InvalidOperationException("Paste the 32-character Client ID, not a client secret.");
  setupClientId=id;try{File.WriteAllText(Path.Combine(Path.GetDirectoryName(configPath),"spotify-client-id.txt"),id);}catch{}
  await gate.WaitAsync(cancellation);
  try{
   string verifier=RandomSecret(),state=RandomSecret();Diagnostic("start");Report(progress,"Opening Spotify authorization...");
   var listener=new TcpListener(IPAddress.Loopback,58749);listener.ExclusiveAddressUse=true;
   using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(cancellation)){
    timeout.CancelAfter(TimeSpan.FromMinutes(3));
    try{listener.Start(4);using(timeout.Token.Register(()=>listener.Stop())){
     var parameters=new Dictionary<string,string>{{"client_id",id},{"response_type","code"},{"redirect_uri",RedirectUri},{"scope",Scopes},{"state",state},{"code_challenge_method","S256"},{"code_challenge",Challenge(verifier)}};
     string url="https://accounts.spotify.com/authorize?"+String.Join("&",parameters.Select(x=>Uri.EscapeDataString(x.Key)+"="+Uri.EscapeDataString(x.Value)));
     Process.Start(new ProcessStartInfo(url){UseShellExecute=true});
     string code=null;
     for(int attempt=0;attempt<12&&code==null;attempt++){
      timeout.Token.ThrowIfCancellationRequested();
      using(var socket=await listener.AcceptTcpClientAsync()){
       using(var requestTimeout=CancellationTokenSource.CreateLinkedTokenSource(timeout.Token)){
        requestTimeout.CancelAfter(TimeSpan.FromSeconds(5));using(requestTimeout.Token.Register(()=>socket.Close())){
         var stream=socket.GetStream();var buffer=new byte[8192];int used=0;
         try{while(used<buffer.Length){int read=await stream.ReadAsync(buffer,used,buffer.Length-used,requestTimeout.Token);if(read==0)break;used+=read;if(Encoding.ASCII.GetString(buffer,0,used).Contains("\r\n\r\n"))break;}
          string request=Encoding.ASCII.GetString(buffer,0,used);string first=request.Split(new[]{"\r\n"},StringSplitOptions.None)[0];var parts=first.Split(' ');
          if(used==buffer.Length||parts.Length!=3||parts[0]!="GET") {await Respond(stream,false,"Unexpected request.",requestTimeout.Token);continue;}
          bool declined=false;string callbackError=null;
          try{code=ReadCallback(parts[1],state);}
          catch(OperationCanceledException){declined=true;callbackError="Spotify connection was cancelled.";}
          catch(InvalidOperationException){callbackError="Callback verification failed. Return to Neon Deck and try again.";}
          await Respond(stream,code!=null,callbackError??"Authorization received. Return to Neon Deck to finish connecting.",requestTimeout.Token);
          if(declined)throw new OperationCanceledException("Spotify authorization was declined.");
         }catch(IOException){timeout.Token.ThrowIfCancellationRequested();}catch(ObjectDisposedException){timeout.Token.ThrowIfCancellationRequested();}
        }
       }
      }
     }
     if(code==null)throw new InvalidOperationException("No valid Spotify callback was received. Try Connect again.");
     Diagnostic("callback-verified");Report(progress,"Authorization received. Connecting securely to Spotify...");
     var token=await RequestToken(new Dictionary<string,string>{{"grant_type","authorization_code"},{"client_id",id},{"code",code},{"redirect_uri",RedirectUri},{"code_verifier",verifier}},timeout.Token);
     string newRefresh=Text(token,"refresh_token"),newAccess=Text(token,"access_token");
     if(newRefresh.Length==0||newAccess.Length==0)throw new InvalidOperationException("Spotify did not provide a complete connection. Try again.");
     Report(progress,"Spotify accepted the connection. Saving it securely...");
     try{Save(id,newRefresh);}catch(CryptographicException){throw new SpotifyConnectionException("storage-encryption","Windows couldn't encrypt the saved connection. See the connection diagnostic.");}catch(UnauthorizedAccessException){throw new SpotifyConnectionException("storage-access","Windows denied access to Neon Deck's connection file.");}catch(IOException){throw new SpotifyConnectionException("storage-write","The connection file couldn't be saved. Check free disk space and file access.");}
     clientId=id;refreshToken=newRefresh;accessToken=newAccess;expires=DateTime.UtcNow.AddSeconds(Number(token,"expires_in"));RetryAfterUtc=DateTime.MinValue;Diagnostic("connected");
    }}catch(SocketException){if(timeout.IsCancellationRequested)throw new OperationCanceledException("Spotify sign-in timed out or was cancelled.");throw new InvalidOperationException("The local sign-in port is busy. Close another Neon Deck connection and retry.");}
    catch(ObjectDisposedException){throw new OperationCanceledException("Spotify sign-in timed out or was cancelled.");}
    finally{listener.Stop();}
   }
  }catch(Exception ex){var known=ex as SpotifyConnectionException;Diagnostic(known!=null?known.Code:ex is OperationCanceledException?"cancelled":"unexpected-"+ex.GetType().Name);throw;}
  finally{gate.Release();}
 }
 static void Report(IProgress<string> progress,string message){if(progress!=null)progress.Report(message);}
 void Diagnostic(string code){LastDiagnostic=DateTime.UtcNow.ToString("s")+"Z; stage="+code+"; runtime="+Environment.Version+"; TLS="+ServicePointManager.SecurityProtocol;try{File.WriteAllText(Path.Combine(Path.GetDirectoryName(configPath),"connection-diagnostic.txt"),LastDiagnostic);}catch{}}
 static async Task Respond(NetworkStream stream,bool ok,string message,CancellationToken ct){var body=Encoding.UTF8.GetBytes(message);var header=Encoding.ASCII.GetBytes("HTTP/1.1 "+(ok?"200 OK":"400 Bad Request")+"\r\nContent-Type: text/plain; charset=utf-8\r\nContent-Length: "+body.Length+"\r\nCache-Control: no-store\r\nContent-Security-Policy: default-src 'none'\r\nConnection: close\r\n\r\n");await stream.WriteAsync(header,0,header.Length,ct);await stream.WriteAsync(body,0,body.Length,ct);}
 async Task<Dictionary<string,object>> RequestToken(Dictionary<string,string> fields,CancellationToken ct){
  try{using(var content=new FormUrlEncodedContent(fields))using(var response=await http.PostAsync("https://accounts.spotify.com/api/token",content,ct)){
   string body=await response.Content.ReadAsStringAsync();
   if(!response.IsSuccessStatusCode){string error="unknown";try{error=Text(Object(json.DeserializeObject(body)),"error");}catch{}
    string safe=SafeOAuthError(error);Diagnostic("token-http-"+(int)response.StatusCode+"-"+safe);
    throw new SpotifyConnectionException("token-http-"+(int)response.StatusCode+"-"+safe,OAuthErrorMessage((int)response.StatusCode,safe));
   }
   Diagnostic("token-received");return Object(json.DeserializeObject(body));
  }}catch(HttpRequestException error){Exception cause=error;while(cause.InnerException!=null)cause=cause.InnerException;var web=error.InnerException as WebException;string detail=web!=null?web.Status.ToString():cause.GetType().Name;throw new SpotifyConnectionException("secure-network-"+detail,"Secure connection to Spotify failed ("+detail+"). Use Copy diagnostic so the next step can be identified.");}
  catch(TaskCanceledException){if(ct.IsCancellationRequested)throw;throw new SpotifyConnectionException("token-timeout","Spotify's token request timed out. Check your connection and retry.");}
 }
 public static string SafeOAuthError(string error){return new[]{"invalid_grant","invalid_client","invalid_request","invalid_scope","unsupported_grant_type","temporarily_unavailable","server_error"}.Contains(error)?error:"unknown";}
 public static string OAuthErrorMessage(int status,string error){if(error=="invalid_grant")return "Spotify rejected an expired or invalid authorization code. Click Connect for a fresh sign-in; don't reload the callback tab.";if(error=="invalid_client")return "Spotify rejected the Client ID. Check the app's public Client ID and retry.";if(error=="invalid_scope")return "Spotify rejected the requested read permissions. Check the developer app's Web API access.";if(error=="invalid_request")return "Spotify rejected the authorization request. Check the exact redirect URI in the developer app.";return "Spotify token request failed (HTTP "+status+", "+error+"). Use Copy diagnostic, then retry.";}
 async Task<string> Access(CancellationToken ct){
  if(!Connected)throw new InvalidOperationException("Connect Spotify to load upcoming songs.");
  if(accessToken.Length>0&&expires>DateTime.UtcNow.AddSeconds(60))return accessToken;
  var token=await RequestToken(new Dictionary<string,string>{{"grant_type","refresh_token"},{"client_id",clientId},{"refresh_token",refreshToken}},ct);
  string next=Text(token,"access_token");if(next.Length==0)throw new InvalidOperationException("Spotify did not return an access token. Reconnect Spotify.");
  string rotated=Text(token,"refresh_token");if(rotated.Length>0){Save(clientId,rotated);refreshToken=rotated;}
  accessToken=next;expires=DateTime.UtcNow.AddSeconds(Number(token,"expires_in"));return accessToken;
 }
 public async Task<QueueSnapshot> GetQueueAsync(CancellationToken ct){
  await gate.WaitAsync(ct);
  try{
   if(DateTime.UtcNow<RetryAfterUtc)throw new InvalidOperationException("Spotify is limiting requests. Queue refresh will resume automatically.");
   for(int attempt=0;attempt<2;attempt++){
    string token=await Access(ct);
    using(var request=new HttpRequestMessage(HttpMethod.Get,"https://api.spotify.com/v1/me/player/queue")){
     request.Headers.Authorization=new AuthenticationHeaderValue("Bearer",token);
     using(var response=await http.SendAsync(request,ct)){
      if(response.StatusCode==HttpStatusCode.Unauthorized&&attempt==0){accessToken="";expires=DateTime.MinValue;continue;}
      if((int)response.StatusCode==429){double seconds=60;if(response.Headers.RetryAfter!=null){if(response.Headers.RetryAfter.Delta.HasValue)seconds=response.Headers.RetryAfter.Delta.Value.TotalSeconds;else if(response.Headers.RetryAfter.Date.HasValue)seconds=(response.Headers.RetryAfter.Date.Value-DateTimeOffset.UtcNow).TotalSeconds;}RetryAfterUtc=DateTime.UtcNow.AddSeconds(Math.Max(15,seconds));throw new InvalidOperationException("Spotify is limiting requests. Queue refresh will resume automatically.");}
      if(response.StatusCode==HttpStatusCode.Forbidden)throw new InvalidOperationException("Spotify denied queue access. Check Premium, the app's allowed users, and reconnect.");
      if(!response.IsSuccessStatusCode)throw new InvalidOperationException("Spotify queue is temporarily unavailable.");
      return ParseQueue(await response.Content.ReadAsStringAsync());
     }
    }
   }
   throw new InvalidOperationException("Spotify authorization expired. Reconnect Spotify.");
  }finally{gate.Release();}
 }
 public async Task DisconnectAsync(){await gate.WaitAsync();try{if(File.Exists(configPath))File.Delete(configPath);clientId=refreshToken=accessToken="";expires=DateTime.MinValue;RetryAfterUtc=DateTime.MinValue;}finally{gate.Release();}}
 void Save(string id,string token){var encrypted=ProtectedData.Protect(Encoding.UTF8.GetBytes(token),null,DataProtectionScope.CurrentUser);string text=json.Serialize(new Dictionary<string,object>{{"client_id",id},{"protected_refresh_token",Convert.ToBase64String(encrypted)}});string temp=configPath+".tmp";File.WriteAllText(temp,text);if(File.Exists(configPath))File.Replace(temp,configPath,null);else File.Move(temp,configPath);}
 public static QueueSnapshot ParseQueue(string text){
  var serializer=new JavaScriptSerializer{MaxJsonLength=1048576};var root=Object(serializer.DeserializeObject(text));
  var result=new QueueSnapshot{Current=Track(Value(root,"currently_playing"))};
  foreach(var item in Array(Value(root,"queue"))){var track=Track(item);if(track!=null)result.Tracks.Add(track);if(result.Tracks.Count==5)break;}
  return result;
 }
 static QueueTrack Track(object value){var item=Object(value);if(item.Count==0)return null;var album=Object(Value(item,"album"));if(album.Count==0)album=Object(Value(item,"show"));var artists=Array(Value(item,"artists")).Select(x=>Text(Object(x),"name")).Where(x=>x.Length>0);string artist=String.Join(", ",artists);if(artist.Length==0)artist=Text(album,"publisher");
  var images=Array(Value(album,"images"));if(images.Length==0)images=Array(Value(item,"images"));string cover=images.Reverse().Select(x=>Text(Object(x),"url")).FirstOrDefault(x=>SafeCover(x))??"";
  return new QueueTrack{Name=Clean(Text(item,"name")),Artist=Clean(artist),Album=Clean(Text(album,"name")),DurationMs=Math.Max(0,Number(item,"duration_ms")),CoverUrl=cover};
 }
 public static bool SafeCover(string url){Uri uri;return Uri.TryCreate(url,UriKind.Absolute,out uri)&&uri.Scheme=="https"&&(uri.Host=="i.scdn.co"||uri.Host=="mosaic.scdn.co");}
 static string Clean(string value){return new string(value.Where(x=>!Char.IsControl(x)).Take(240).ToArray());}
 static object Value(Dictionary<string,object> data,string key){object result;return data.TryGetValue(key,out result)?result:null;}
 static string Text(Dictionary<string,object> data,string key){return Value(data,key) as string??"";}
 static int Number(Dictionary<string,object> data,string key){int value;return Int32.TryParse(Convert.ToString(Value(data,key)),out value)?value:0;}
 static object[] Array(object value){return value as object[]??new object[0];}
 static Dictionary<string,object> Object(object value){return value as Dictionary<string,object>??new Dictionary<string,object>();}
 public void Dispose(){http.Dispose();}
}
}
