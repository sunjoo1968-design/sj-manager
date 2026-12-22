using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SJ;
public record Package(string Name,string Module,string Legacy,string Repo,string Tag,string Version,string Asset,string Hash,string Dll)
{
 public int Stamp {get;init;}
 public string[] Required {get;init;}=[];
 public bool Limited {get;init;}
 public string Notes {get;init;}="";
 public string Date {get;init;}="";
 public bool Native=>Module.Length>0;
 public string Link=>"https://github.com/"+Repo+"/releases/tag/"+Tag;
 public string Url=>"https://github.com/"+Repo+"/releases/download/"+Tag+"/"+Asset;
 public static Package[] Catalog(){
  using var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("catalog.json")!;
  return JsonSerializer.Deserialize<Package[]>(stream)!;
 }
}
public sealed class Preferences {
 public string Root {get;set;}=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"obs-studio");
 public string TallyRoot {get;set;}="";
 public bool Auto {get;set;}=true;
 public bool Latest {get;set;}=true;
 public HashSet<string> Hold {get;set;}=new();
 public static string Home=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"SunjooAn","SJ-Manager");
 static string FileName=>Path.Combine(Home,"settings.json");
 public static Preferences Load(){
  try{
   var settings=JsonSerializer.Deserialize<Preferences>(File.ReadAllText(FileName))??new();
   if(!Path.IsPathFullyQualified(settings.Root)||!new Engine(settings.Root).ObsVersion.StartsWith("33."))settings.Root=new Preferences().Root;
   return settings;
  }catch{return new();}
 }
 public void Save(){Directory.CreateDirectory(Home);File.WriteAllText(FileName+".tmp",JsonSerializer.Serialize(this));File.Move(FileName+".tmp",FileName,true);}
}
public static partial class Online {
 static readonly HttpClient http=new(){Timeout=TimeSpan.FromSeconds(20),DefaultRequestHeaders={{"User-Agent","SJ-Manager/0.2.14"}}};
 public record Feed(int Schema,Package[] Products);
 public record Result(Package[] Products,string Status,bool OnlineNow){
  public Package? Update=>Products.FirstOrDefault(x=>x.Name=="SJ-Manager"&&Version.Parse(x.Version)>Version.Parse("0.2.14"));
 }
 const string FeedUrl="https://raw.githubusercontent.com/sunjoo1968-design/sj-update-catalog/main/catalog.json";
 internal static Package[] ReadFeed(byte[] bytes){
  if(bytes.Length>2_000_000)throw new InvalidDataException();
  var data=JsonSerializer.Deserialize<Feed>(bytes)!;
  if(data.Schema!=1)throw new InvalidDataException();
  var index=data.Products.ToDictionary(x=>x.Name);
  var manager=new Package("SJ-Manager","","","sunjoo1968-design/sj-manager","v0.2.14","0.2.14","SJ-Manager-v0.2.14-OBS33-win64.zip","","");
  return Package.Catalog().Append(manager).Select(seed=>{
   if((seed.Name is TallyHub.Name or TallySetup.BridgeName)&&!index.ContainsKey(seed.Name))return seed;
   var item=index[seed.Name];
   bool ValidHash(string h)=>Regex.IsMatch(h,@"\A[A-F0-9]{64}\z");
   if(item.Repo!=seed.Repo||!Regex.IsMatch(item.Version,@"\A\d+\.\d+\.\d+\z")||!ValidHash(item.Hash)||
      !Regex.IsMatch(item.Tag,@"\A"+Regex.Escape(seed.Tag.Split(seed.Version)[0])+Regex.Escape(item.Version)+@"(-sj\d+)?\z")||
      !Regex.IsMatch(item.Asset,@"\A"+Regex.Escape(Regex.Replace(seed.Asset.Replace(seed.Version,item.Version),@"-sj\d+\.zip$",".zip")).Replace(@"\.zip",@"(-sj\d+)?\.zip")+@"\z")||
      item.Required.Any(f=>f.Contains("..")||Path.IsPathRooted(f)||f.Contains(':'))||
      (seed.Native&&!ValidHash(item.Dll)))throw new InvalidDataException(seed.Name);
   if(Version.Parse(item.Version)<Version.Parse(seed.Version))return seed;
   if(seed.Hash!=""&&seed.Version==item.Version&&seed.Hash!=item.Hash)throw new InvalidDataException(seed.Name);
   return seed with{Tag=item.Tag,Asset=item.Asset,Version=item.Version,Hash=item.Hash,Dll=item.Dll,Stamp=item.Stamp,
    Required=item.Required,Date=item.Date,Notes=item.Notes};
  }).ToArray();
 }
 internal static HttpRequestMessage FreshRequest(){
  var request=new HttpRequestMessage(HttpMethod.Get,FeedUrl+"?check="+Guid.NewGuid().ToString("N"));
  request.Headers.CacheControl=new System.Net.Http.Headers.CacheControlHeaderValue{
   NoCache=true,NoStore=true,MaxAge=TimeSpan.Zero
  };
  return request;
 }
 public static async Task<Result> CatalogUpdate(){
  var file=Path.Combine(Preferences.Home,"public-catalog.bin");
  try{
   using var request=FreshRequest();
   using var response=await http.SendAsync(request).ConfigureAwait(false);
   response.EnsureSuccessStatusCode();
   var bytes=await response.Content.ReadAsByteArrayAsync().ConfigureAwait(false);
   var products=ReadFeed(bytes);
   var tmp=file+Guid.NewGuid().ToString("N");
   try{
    Directory.CreateDirectory(Preferences.Home);
    File.WriteAllBytes(tmp,ProtectedData.Protect(bytes,null,DataProtectionScope.CurrentUser));
    File.Move(tmp,file,true);
   }catch{return new(products,"통합 목록 확인 · 캐시 저장 실패",true);}
   return new(products,"통합 목록 확인  "+DateTime.Now.ToString("HH:mm"),true);
  }catch{
   try{
    var cached=ReadFeed(ProtectedData.Unprotect(File.ReadAllBytes(file),null,DataProtectionScope.CurrentUser));
    return new(cached,"조회 실패 · 마지막 확인 "+File.GetLastWriteTime(file).ToString("MM-dd HH:mm"),false);
   }catch{return new(Package.Catalog(),"조회 실패 · 내장 배포 목록 사용",false);}
  }
 }
 public static Package[] ParseReleases(Package[] group,string json){
  using var data=JsonDocument.Parse(json);
  return group.Select(p=>{
   var best=p with{Limited=true};
   foreach(var r in data.RootElement.EnumerateArray()){
    if(r.GetProperty("draft").GetBoolean()||r.GetProperty("prerelease").GetBoolean())continue;
    var tag=r.GetProperty("tag_name").GetString()!;
    var match=Regex.Match(tag,"^"+Regex.Escape(p.Tag).Replace(Regex.Escape(p.Version),@"(\d+\.\d+\.\d+)")+"$");
    if(!match.Success||!Version.TryParse(match.Groups[1].Value,out var v)||v<Version.Parse(best.Version))continue;
    string asset=p.Asset.Replace(p.Version,v.ToString());
    foreach(var a in r.GetProperty("assets").EnumerateArray()){
     if(a.GetProperty("name").GetString()!=asset)continue;
     string digest=a.TryGetProperty("digest",out var d)?d.GetString()??"":"";
     var basis=v.ToString()==p.Version?p:p with{Tag=tag,Version=v.ToString(),Asset=asset,Dll="",Stamp=0,Required=[],Hash=Regex.IsMatch(digest,"^sha256:[a-fA-F0-9]{64}$")?digest[7..].ToUpperInvariant():""};
     best=basis with{Limited=false,Notes=r.GetProperty("body").GetString()??"",Date=r.GetProperty("published_at").GetDateTimeOffset().ToLocalTime().ToString("yyyy-MM-dd")};
    }
   }
   return best;
  }).ToArray();
 }
 public static async Task<string> Download(Package p,IProgress<double>? progress=null){
  if(p.Hash.Length!=64||!Regex.IsMatch(p.Hash,"^[a-fA-F0-9]{64}$"))throw new Exception("검증 가능한 설치 파일이 없습니다.");
  string path=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".zip");
  try{
   using var res=await http.GetAsync(p.Url,HttpCompletionOption.ResponseHeadersRead);
   res.EnsureSuccessStatusCode();
   using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(3));
   using var input=await res.Content.ReadAsStreamAsync(timeout.Token);
   using var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write);
   byte[] buf=new byte[81920];int n;
   while((n=await input.ReadAsync(buf,timeout.Token))>0){
    if(output.Length+n>512L*1024*1024)throw new Exception("파일 크기 제한 초과");
    await output.WriteAsync(buf.AsMemory(0,n),timeout.Token);
    if(res.Content.Headers.ContentLength is long total&&total>0)progress?.Report((double)output.Length/total);
   }
   return path;
  }catch{File.Delete(path);throw;}
 }
}
public record Snapshot(string Dir,string Module,string Version,DateTime Time);
public sealed partial class Engine {
 public readonly string Root,Base,Plugins,Backups;
 public readonly bool Portable;
 public Engine(string root){
  Root=Path.GetFullPath(root);
  Portable=File.Exists(Path.Combine(Root,"portable_mode.txt"))||File.Exists(Path.Combine(Root,"portable_mode"));
  Base=Portable?Root:Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),"obs-studio");
  Plugins=Path.Combine(Base,"plugins");
  Backups=Path.Combine(Base,"SJ-Manager-Backups");
 }
 public string Menu=>Path.Combine(Plugins,"sj-manager");
 public bool Registered=>File.Exists(Path.Combine(Menu,"sj-manager.dll"))&&File.Exists(Path.Combine(Menu,"data","SJ-Manager.exe"));
 public void Register(bool replace=false){
  if(!ObsVersion.StartsWith("33.")||Running)throw new Exception("OBS 33 종료 후 등록하세요.");
  Guard(Menu);
  if(Directory.Exists(Menu)&&!(replace&&Registered))throw new Exception("기존 sj-manager 폴더를 확인하세요. 기존 설치본은 덮어쓰지 않습니다.");
  var stage=Path.Combine(Base,"SJ-Manager-Work",Guid.NewGuid().ToString("N"));
  Guard(stage);
  Directory.CreateDirectory(Path.Combine(stage,"data"));
  try{
   foreach(var pair in new[]{("launcher.dll","sj-manager.dll"),("manifest.json","data/manifest.json")}){
    using var src=Assembly.GetExecutingAssembly().GetManifestResourceStream(pair.Item1)!;
    using var dest=File.Create(Path.Combine(stage,pair.Item2));src.CopyTo(dest);
   }
   var self=Environment.ProcessPath!;
   var copy=Path.Combine(stage,"data","SJ-Manager.exe");
   File.Copy(self,copy);
   if(Sha(copy)!=Sha(self))throw new Exception("관리 프로그램 복사 오류");
   Directory.CreateDirectory(Plugins);
   if(Running)throw new Exception("OBS 실행 감지");
   var prev=Path.Combine(Base,"SJ-Manager-Work",Guid.NewGuid().ToString("N"));
   bool upgrade=replace&&Registered;
   if(upgrade)Directory.Move(Menu,prev);
   try{Directory.Move(stage,Menu);}catch{if(upgrade)Directory.Move(prev,Menu);throw;}
  }finally{if(Directory.Exists(stage))Directory.Delete(stage,true);}
 }
 public string Obs=>Path.Combine(Root,"bin","64bit","obs64.exe");
 public string ObsVersion=>File.Exists(Obs)?FileVersionInfo.GetVersionInfo(Obs).ProductVersion??"":"";
 public static bool Running{
  get{
   foreach(string name in new[]{"obs64","obs32","obs"}){
    var list=Process.GetProcessesByName(name);
    foreach(var item in list)item.Dispose();
    if(list.Length!=0)return true;
   }
   return false;
  }
 }
 public static string Sha(string path){using var f=File.OpenRead(path);return Convert.ToHexString(SHA256.HashData(f));}
 public string Folder(Package p)=>Path.Combine(Plugins,p.Module);
 public string Binary(Package p)=>Path.Combine(Folder(p),p.Module+".dll");
 public string[] Conflicts(Package p)=>new[]{p.Module,p.Legacy}.Where(x=>x!="").SelectMany(x=>new[]{
  Path.Combine(Root,"obs-plugins","64bit",x+".dll"),Path.Combine(Plugins,x,x+".dll"),
  Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"obs-studio","plugins",x,"bin","64bit",x+".dll")
 }).Where(x=>!x.Equals(Binary(p),StringComparison.OrdinalIgnoreCase)&&File.Exists(x)).ToArray();
 public string Installed(Package p){
  if(!p.Native)return p.Name=="SJ-Controller Pro"?DeckVersion():"별도 관리";
  if(!File.Exists(Binary(p)))return Directory.Exists(Folder(p))?"불완전":"—";
  var dll=Binary(p);
  if(p.Dll!=""&&Sha(dll)==p.Dll)return p.Version;
  try{
   var path=Path.Combine(Folder(p),"data","manifest.json");
   if(File.Exists(path)){
    using var m=JsonDocument.Parse(File.ReadAllText(path));
    if(m.RootElement.GetProperty("name").GetString()==p.Module&&Version.TryParse(m.RootElement.GetProperty("version").GetString(),out var v))return v.ToString(3);
   }
  }catch{}
  var info=FileVersionInfo.GetVersionInfo(dll);
  return info.FileMajorPart+info.FileMinorPart+info.FileBuildPart>0?$"{info.FileMajorPart}.{info.FileMinorPart}.{info.FileBuildPart}":"미확인";
 }
 internal static void Guard(string path){
  for(var d=new DirectoryInfo(path);d!=null;d=d.Parent)
   if(d.LinkTarget!=null||d.Exists&&d.Attributes.HasFlag(FileAttributes.ReparsePoint))throw new Exception("연결 폴더는 지원하지 않습니다.");
 }
 static IEnumerable<string> Files(string dir){
  Guard(dir);
  foreach(var f in Directory.EnumerateFileSystemEntries(dir)){
   var attr=File.GetAttributes(f);
   if(attr.HasFlag(FileAttributes.ReparsePoint))throw new Exception("링크는 백업할 수 없습니다.");
   if(attr.HasFlag(FileAttributes.Directory)){foreach(var child in Files(f))yield return child;}
   else yield return f;
  }
 }
 static Dictionary<string,string> Map(string dir)=>Files(dir).ToDictionary(f=>Path.GetRelativePath(dir,f),Sha);
 static void Copy(string src,string dst){
  foreach(var f in Files(src)){
   string dest=Path.Combine(dst,Path.GetRelativePath(src,f));
   Directory.CreateDirectory(Path.GetDirectoryName(dest)!);File.Copy(f,dest);
  }
 }
 static void Validate(string dir,Dictionary<string,string> expected){
  var actual=Map(dir);
  if(expected.Count!=actual.Count||actual.Any(k=>!expected.TryGetValue(k.Key,out var h)||h!=k.Value))throw new Exception("백업 무결성 오류");
 }
 void Check(Package p){
  if(!p.Native||!Package.Catalog().Any(x=>x.Module==p.Module))throw new Exception("관리 대상이 아닙니다.");
  if(!ObsVersion.StartsWith("33.")||!File.Exists(Path.Combine(Root,"bin","64bit","obs.dll")))throw new Exception("OBS 33 경로를 확인하세요.");
  if(Running)throw new Exception("OBS 종료 후 진행하세요.");
  Guard(Plugins);Guard(Backups);Guard(Folder(p));
  if(Conflicts(p).Length>0)throw new Exception("다른 설치 경로가 발견되었습니다. 시스템 진단을 확인하세요.");
 }
 public Snapshot Backup(Package p)=>SaveSnapshot(p,false);
 Snapshot SaveSnapshot(Package p,bool incomplete){
  Check(p);
  if(!incomplete&&!File.Exists(Binary(p)))throw new Exception("설치 파일이 없습니다.");
  string dir=Path.Combine(Backups,p.Module,Guid.NewGuid().ToString("N"));
  Guard(dir);
  var snap=new Snapshot(dir,p.Module,Installed(p),DateTime.Now);
  var hashes=Map(Folder(p));string copy=Path.Combine(dir,"files");Directory.CreateDirectory(copy);Copy(Folder(p),copy);Validate(copy,hashes);
  File.WriteAllText(Path.Combine(dir,"hashes.json"),JsonSerializer.Serialize(hashes));
  File.WriteAllText(Path.Combine(dir,"backup.json"),JsonSerializer.Serialize(snap));
  return snap;
 }
 public IEnumerable<Snapshot> History(Package p){
  string parent=Path.Combine(Backups,p.Module);
  Guard(parent);
  if(!Directory.Exists(parent))yield break;
  foreach(var dir in Directory.EnumerateDirectories(parent)){
   Guard(dir);
   string f=Path.Combine(dir,"backup.json");
   if(!File.Exists(f))continue;
   var s=JsonSerializer.Deserialize<Snapshot>(File.ReadAllText(f))!;
   if(s.Module==p.Module)yield return s with {Dir=dir};
  }
 }
 public void Restore(Package p,Snapshot s){
  Check(p);
  if(!History(p).Contains(s))throw new Exception("백업 위치 불일치");
  string files=Path.Combine(s.Dir,"files");
  if(!File.Exists(Path.Combine(files,p.Module+".dll")))throw new Exception("DLL이 없던 백업입니다. 보관된 파일만 확인할 수 있습니다.");
  var hashes=JsonSerializer.Deserialize<Dictionary<string,string>>(File.ReadAllText(Path.Combine(s.Dir,"hashes.json")))!;
  Validate(files,hashes);
  Replace(p,temp=>{Copy(files,temp);Validate(temp,hashes);});
 }
 public void Install(Package p,string zip){
  Check(p);
  using var stream=File.OpenRead(zip);
  if(Convert.ToHexString(SHA256.HashData(stream))!=p.Hash)throw new Exception("다운로드 SHA-256 불일치");
  stream.Position=0;
  using var z=new ZipArchive(stream,ZipArchiveMode.Read);
  Replace(p,temp=>{
   bool bridge=p.Name==TallySetup.BridgeName;
   if(bridge&&Directory.Exists(Folder(p)))Copy(Folder(p),temp);
   string prefix="plugins/"+p.Module+"/";long remaining=1024L*1024*1024;
   foreach(var e in z.Entries){
    if(!e.FullName.StartsWith(prefix,StringComparison.Ordinal)||e.FullName.EndsWith('/'))continue;
    var rel=e.FullName[prefix.Length..];
    if(rel.Split('/').Any(x=>x is "." or ".." or ""||x.IndexOfAny(Path.GetInvalidFileNameChars())>=0||x.EndsWith(' ')||x.EndsWith('.'))||(remaining-=e.Length)<0)throw new Exception("잘못된 ZIP 경로 또는 크기");
    if(bridge&&rel is not ("sj-tally.dll" or "data/manifest.json" or "data/bridge-LICENSE"))throw new InvalidDataException("브리지 구성 오류");
    var dest=Path.GetFullPath(Path.Combine(temp,rel));
    if(!dest.StartsWith(temp+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new Exception("ZIP 경로 오류");
    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);e.ExtractToFile(dest,bridge);
   }
   if(bridge&&(p.Dll.Length!=64||new[]{"sj-tally.dll","data/manifest.json","data/bridge-LICENSE"}.Any(n=>z.Entries.Count(e=>e.FullName==prefix+n)!=1)||TallySetup.BridgeVersion(temp)!=Version.Parse(p.Version)))throw new InvalidDataException("브리지 버전 및 파일 확인 필요");
   var dll=Path.Combine(temp,p.Module+".dll");
   if(!File.Exists(dll)||!ValidModule(File.ReadAllBytes(dll)))throw new Exception("유효한 Windows x64 DLL이 아닙니다.");
   if(p.Dll!=""&&Sha(dll)!=p.Dll)throw new Exception("DLL 해시 오류");
   var data=Path.Combine(temp,"data");Directory.CreateDirectory(data);
   var manifest=Path.Combine(data,"manifest.json");
   if(!File.Exists(manifest))File.WriteAllText(manifest,JsonSerializer.Serialize(new{name=p.Module,id="com.sunjooan.obs."+p.Module,version=p.Version,authors=new[]{"SunjooAn"},description=p.Name,display_name=p.Name,os_arch="windows-x64"}));
  });
 }
 void Replace(Package p,Action<string> fill){
  var target=Folder(p);var work=Path.Combine(Base,"SJ-Manager-Work",Guid.NewGuid().ToString("N"));
  Guard(work);var next=Path.Combine(work,"next");var old=Path.Combine(work,"old");
  Directory.CreateDirectory(next);
  try{
   fill(next);
   if(!File.Exists(Path.Combine(next,p.Module+".dll")))throw new Exception("DLL 누락");
   var expected=Map(next);Directory.CreateDirectory(Plugins);
   bool exists=Directory.Exists(target);
   if(exists)SaveSnapshot(p,true);
   Check(p);
   if(exists)Directory.Move(target,old);
   try{
    Directory.Move(next,target);
    Validate(target,expected);
   }catch{
    if(!Directory.Exists(next)&&Directory.Exists(target))Directory.Move(target,next);
    if(exists)Directory.Move(old,target);
    throw;
   }
   if(exists)Directory.Delete(old,true);
  }finally{if(!Directory.Exists(old)&&Directory.Exists(work))Directory.Delete(work,true);}
 }
}
