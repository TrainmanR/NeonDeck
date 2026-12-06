using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using NeonDeck;

sealed class FakeSpotify : HttpMessageHandler {
 public int TokenRequests,QueueRequests;
 public string Mode="ok";
 public bool ExpireOnce;
 protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellation){
  if(request.RequestUri.AbsoluteUri=="https://accounts.spotify.com/api/token"){
   TokenRequests++;string fields=await request.Content.ReadAsStringAsync();
   if(!fields.Contains("grant_type=refresh_token")||fields.Contains("client_secret"))throw new Exception("Incorrect PKCE token refresh");
   return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent("{\"access_token\":\"fake-access\",\"expires_in\":3600,\"refresh_token\":\"fake-rotated-refresh\"}")};
  }
  if(request.RequestUri.AbsoluteUri!="https://api.spotify.com/v1/me/player/queue"||request.Method!=HttpMethod.Get)throw new Exception("Unexpected network request");
  if(request.Headers.Authorization==null||request.Headers.Authorization.ToString()!="Bearer fake-access")throw new Exception("Missing bearer authorization");
  QueueRequests++;
  if(ExpireOnce){ExpireOnce=false;return new HttpResponseMessage(HttpStatusCode.Unauthorized);}
  if(Mode=="limit"){var response=new HttpResponseMessage((HttpStatusCode)429);response.Headers.RetryAfter=new RetryConditionHeaderValue(TimeSpan.FromSeconds(120));return response;}
  if(Mode=="forbidden")return new HttpResponseMessage(HttpStatusCode.Forbidden);
  return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent("{\"currently_playing\":null,\"queue\":[]}")};
 }
}
static class QueueTests {
 static int checks;
 static void Check(bool value,string name){checks++;if(!value)throw new Exception(name);}
 static void Reject(Action action,string name){bool rejected=false;try{action();}catch{rejected=true;}Check(rejected,name);}
 static async Task Run(){
  Check(SpotifyQueueClient.Challenge("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk")=="E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM","RFC 7636 S256 challenge");
  string state=new string('s',43);
  Check(SpotifyQueueClient.ReadCallback("/callback?code=a%2Bb&state="+state,state)=="a+b","Encoded authorization code");
  Reject(()=>SpotifyQueueClient.ReadCallback("/callback?code=a&state=wrong",state),"Reject mismatched state");
  Reject(()=>SpotifyQueueClient.ReadCallback("/callback?state="+state,state),"Reject missing code");
  Reject(()=>SpotifyQueueClient.ReadCallback("/callback?error=access_denied&state="+state,state),"Honor denied permission");
  Reject(()=>SpotifyQueueClient.ReadCallback("https://example.com/callback?code=a&state="+state,state),"Reject non-loopback request targets");
  Check(!SpotifyQueueClient.SameState("short","short"),"Reject weak callback state");
  Check(SpotifyQueueClient.ValidClientId(new string('a',32))&&!SpotifyQueueClient.ValidClientId("a secret"),"Validate public Client ID");
  Check(SpotifyQueueClient.SafeOAuthError("invalid_grant")=="invalid_grant"&&SpotifyQueueClient.SafeOAuthError("secret=do-not-display")=="unknown","Never display arbitrary OAuth error payloads");
  Check(SpotifyQueueClient.OAuthErrorMessage(400,"invalid_grant").Contains("fresh sign-in"),"Give fresh-code guidance after invalid_grant");
  Check(SpotifyQueueClient.SafeCover("https://i.scdn.co/image/test")&&!SpotifyQueueClient.SafeCover("http://i.scdn.co/image/test")&&!SpotifyQueueClient.SafeCover("https://example.com/image/test"),"Restrict cover requests to Spotify HTTPS CDN");
  var items=new List<object>();
  for(int i=0;i<7;i++){
   var album=new Dictionary<string,object>{{"name","Album"},{"images",new[]{new Dictionary<string,object>{{"url","https://i.scdn.co/image/test"}}}}};
   var artists=new[]{new Dictionary<string,object>{{"name","Artist"}}};
   items.Add(new Dictionary<string,object>{{"name","Track "+i},{"duration_ms",123000},{"artists",artists},{"album",album}});
  }
  string data=new JavaScriptSerializer().Serialize(new Dictionary<string,object>{{"currently_playing",null},{"queue",items}});
  var queue=SpotifyQueueClient.ParseQueue(data);
  Check(queue.Tracks.Count==5&&queue.Tracks[0].Name=="Track 0"&&queue.Tracks[4].Name=="Track 4","Keep real queue order and first five tracks");
  Check(queue.Tracks[0].Artist=="Artist"&&queue.Tracks[0].Duration=="2:03"&&queue.Tracks[0].Album=="Album","Metadata and timing");
  Check(SpotifyQueueClient.ParseQueue("{\"currently_playing\":null,\"queue\":[null]}").Tracks.Count==0,"Handle empty and null queue entries");
  var episode=SpotifyQueueClient.ParseQueue("{\"queue\":[{\"name\":\"Episode\",\"show\":{\"name\":\"Show\",\"publisher\":\"Publisher\"},\"duration_ms\":3700000}]}");
  Check(episode.Tracks[0].Artist=="Publisher"&&episode.Tracks[0].Duration=="1:01:40","Podcast metadata and long duration");
  string directory=Path.Combine(Path.GetFullPath("work"),"queue-test-data-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(directory);
  var fake=new FakeSpotify();
  using(var client=new SpotifyQueueClient(directory,fake)){
   typeof(SpotifyQueueClient).GetMethod("Save",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(client,new object[]{new string('a',32),"fake-initial-refresh"});
  }
  var service=new FakeSpotify();
  using(var client=new SpotifyQueueClient(directory,service)){
   Check(client.Connected,"Load DPAPI-protected connection");
   await client.GetQueueAsync(CancellationToken.None);
   Check(service.TokenRequests==1&&service.QueueRequests==1,"Refresh before queue request");
   string stored=File.ReadAllText(Path.Combine(directory,"spotify-connection.json"));
   Check(!stored.Contains("fake-initial-refresh")&&!stored.Contains("fake-rotated-refresh")&&!stored.Contains("fake-access"),"Never save tokens as plaintext");
   service.ExpireOnce=true;await client.GetQueueAsync(CancellationToken.None);
   Check(service.TokenRequests==2&&service.QueueRequests==3,"Refresh and retry once on 401");
   service.Mode="limit";try{await client.GetQueueAsync(CancellationToken.None);}catch(InvalidOperationException){}
   Check(client.RetryAfterUtc>DateTime.UtcNow.AddSeconds(110),"Honor Spotify Retry-After");
   int requests=service.QueueRequests;try{await client.GetQueueAsync(CancellationToken.None);}catch(InvalidOperationException){}
   Check(service.QueueRequests==requests,"No requests during rate-limit backoff");
   await client.DisconnectAsync();
   Check(!client.Connected&&!File.Exists(Path.Combine(directory,"spotify-connection.json")),"Disconnect clears stored access");
  }
  Console.WriteLine("Passed: "+checks+" queue, OAuth validation, encrypted storage, refresh, and rate-limit checks. No live Spotify requests.");
 }
 static int Main(){try{Run().GetAwaiter().GetResult();return 0;}catch(Exception ex){Console.Error.WriteLine(ex);return 1;}}
}
