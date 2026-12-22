using System.IO;
using System.IO.Compression;
using System.Net;
using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SJ;

public static partial class Online {
 public static readonly Dictionary<string,string> Included=JsonSerializer.Deserialize<Dictionary<string,string>>(
  Assembly.GetExecutingAssembly().GetManifestResourceStream("history.json")!)!;
 public static string[] Entries(Package p,string text)=>Regex.Split(text.Replace("\r",""),@"(?m)^## ")
  .Where(s=>Regex.IsMatch(s,"^"+Regex.Escape(p.Name)+@" v\d+\.\d+\.\d+")).Select(x=>x.Trim()).ToArray();
 public static async Task<string[]> History(Package p){
  var text=await http.GetStringAsync("https://raw.githubusercontent.com/"+p.Repo+"/main/CHANGELOG.md");
  return Entries(p,text);
 }
 public static async Task<string> Verified(Package p,IProgress<double>? progress){
  var path=await Download(p,progress);
  if(Engine.Sha(path)==p.Hash)return path;
  File.Delete(path);throw new Exception("다운로드한 파일의 SHA-256이 다릅니다.");
 }
 public static void CheckDeck(string path,Package p){
  if(p.Name!="SJ-Controller Pro"||Engine.Sha(path)!=p.Hash)throw new InvalidDataException("Stream Deck 파일 검증 실패");
  using var zip=ZipFile.OpenRead(path);
  using var stream=zip.GetEntry("com.sunjooan.sj-controller.sdPlugin/manifest.json")?.Open()??throw new InvalidDataException("플러그인 정보 누락");
  using var json=JsonDocument.Parse(stream);
  var root=json.RootElement;
  if(root.GetProperty("UUID").GetString()!="com.sunjooan.sj-controller"||Version.Parse(root.GetProperty("Version").GetString()!).ToString(3)!=p.Version)
   throw new InvalidDataException("Stream Deck 플러그인 버전 또는 ID 불일치");
 }
 public static string PrepareUpdate(Package release,string path,string folder){
  if(Engine.Sha(path)!=release.Hash)throw new Exception("업데이트 파일이 손상되었습니다.");
  using var zip=ZipFile.OpenRead(path);
  var entry=zip.GetEntry("SJ-Manager.exe")??throw new Exception("관리 프로그램 누락");
  if(entry.Length>256*1024*1024)throw new Exception("설치 파일 크기 확인 필요");
  var stage=Path.Combine(folder,".sj-update-"+Guid.NewGuid().ToString("N"));
  Directory.CreateDirectory(stage);
  var next=Path.Combine(stage,"SJ-Manager.exe");
  entry.ExtractToFile(next);
  var meta=FileVersionInfo.GetVersionInfo(next);
  if(meta.CompanyName!="SunjooAn"||meta.OriginalFilename!="SJ-Manager.dll"||
     $"{meta.FileMajorPart}.{meta.FileMinorPart}.{meta.FileBuildPart}"!=release.Version)throw new Exception("관리 프로그램 버전 정보가 일치하지 않습니다.");
  return next;
 }
 public static void FinishUpdate(int pid){
  var me=Environment.ProcessPath!;
  var stage=new DirectoryInfo(AppContext.BaseDirectory);
  if(!Regex.IsMatch(stage.Name,@"^\.sj-update-[a-f0-9]{32}$")||Path.GetFileName(me)!="SJ-Manager.exe"||stage.LinkTarget!=null)throw new Exception("임시 폴더 확인 필요");
  var target=Path.Combine(stage.Parent!.FullName,"SJ-Manager.exe");
  var meta=FileVersionInfo.GetVersionInfo(target);
  if(meta.CompanyName!="SunjooAn"||meta.OriginalFilename!="SJ-Manager.dll"||new FileInfo(target).LinkTarget!=null||
   Version.Parse(meta.FileVersion!)>=Version.Parse(FileVersionInfo.GetVersionInfo(me).FileVersion!))throw new Exception("교체할 기존 버전 확인 필요");
  try{using var old=Process.GetProcessById(pid);if(!old.WaitForExit(30000))throw new Exception("기존 창 종료 대기 시간 초과");}catch(ArgumentException){}
  if(Engine.Running)throw new Exception("OBS 실행 중입니다.");
  string copy=Path.Combine(stage.FullName,"next.exe"),prior=Path.Combine(stage.FullName,"previous.exe");
  File.Copy(me,copy);File.Replace(copy,target,prior);
  try{Process.Start(new ProcessStartInfo(target){UseShellExecute=false,WorkingDirectory=stage.Parent.FullName});}
  catch{File.Replace(prior,target,null);throw;}
 }
}

public sealed partial class Engine {
 public string Config=>Portable?Path.Combine(Root,"config","obs-studio"):Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"obs-studio");
 public string Basic=>Path.Combine(Config,"basic");
 public string Archive=>Path.Combine(Config,"SJ-Manager-Backup");
 public static string DeckVersion(){
  try{
   var path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"Elgato","StreamDeck","Plugins","com.sunjooan.sj-controller.sdPlugin","manifest.json");
   using var json=JsonDocument.Parse(File.ReadAllText(path));
   return Version.Parse(json.RootElement.GetProperty("Version").GetString()!).ToString(3);
  }catch(FileNotFoundException){return "—";}catch(DirectoryNotFoundException){return "—";}catch{return "미확인";}
 }
 public bool MenuOld=>Registered&&FileVersionInfo.GetVersionInfo(Path.Combine(Menu,"data","SJ-Manager.exe")).FileVersion is string v&&Version.TryParse(v,out var ver)&&ver<new Version(0,2,14,0);
 void Idle(){
  if(Running||!ObsVersion.StartsWith("33."))throw new Exception("OBS 33 경로를 확인하고 OBS를 종료하세요.");
 }
 public string BackupSettings(string kind){
  Idle();
  if(kind is not ("scenes" or "profiles"))throw new Exception("지원하지 않는 항목");
  string dir=Path.Combine(Basic,kind);Guard(Archive);
  var data=Files(dir).ToDictionary(f=>Path.GetRelativePath(dir,f),File.ReadAllBytes);
  if(data.Count==0)throw new Exception("백업 대상이 비어 있습니다.");
  var bytes=ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(data),System.Text.Encoding.UTF8.GetBytes(kind),DataProtectionScope.CurrentUser);
  Directory.CreateDirectory(Archive);
  string dest=Path.Combine(Archive,$"{kind}-{DateTime.Now:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}.sjbak");
  File.WriteAllBytes(dest,bytes);
  if(!File.ReadAllBytes(dest).SequenceEqual(bytes))throw new Exception("설정 백업 검증 실패");
  return dest;
 }
 public void RestoreSettings(string kind,string file){
  Idle();Guard(Archive);Guard(Basic);
  if(kind is not ("scenes" or "profiles")||Path.GetDirectoryName(file)!=Archive||!Path.GetFileName(file).StartsWith(kind+"-")||new FileInfo(file).LinkTarget!=null)throw new Exception("백업 경로 확인 필요");
  var bytes=ProtectedData.Unprotect(File.ReadAllBytes(file),System.Text.Encoding.UTF8.GetBytes(kind),DataProtectionScope.CurrentUser);
  var data=JsonSerializer.Deserialize<Dictionary<string,byte[]>>(bytes)!;
  if(data.Count==0)throw new Exception("빈 백업");
  string dir=Path.Combine(Basic,kind),work=Path.Combine(Archive,Guid.NewGuid().ToString("N"));
  string next=Path.Combine(work,"next"),old=Path.Combine(work,"old");
  Guard(dir);Directory.CreateDirectory(next);Directory.CreateDirectory(Basic);
  try{
   foreach(var pair in data){
    var dest=Path.GetFullPath(Path.Combine(next,pair.Key));
    if(!dest.StartsWith(next+Path.DirectorySeparatorChar,StringComparison.Ordinal)||pair.Key.Contains(':'))throw new Exception("백업 내부 경로 오류");
    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);File.WriteAllBytes(dest,pair.Value);
   }
   Validate(next,data.ToDictionary(x=>x.Key,x=>Convert.ToHexString(SHA256.HashData(x.Value))));
   bool existing=Directory.Exists(dir);
   if(existing&&Directory.EnumerateFileSystemEntries(dir).Any())BackupSettings(kind);
   Idle();
   if(existing)Directory.Move(dir,old);
   try{Directory.Move(next,dir);}catch{if(existing)Directory.Move(old,dir);throw;}
   if(existing)Directory.Delete(old,true);
  }finally{if(!Directory.Exists(old)&&Directory.Exists(work))Directory.Delete(work,true);}
 }
 public void Migrate(Package p,string zip){
  Idle();Guard(Backups);Guard(Plugins);
  if(!Package.Catalog().Any(x=>x.Native&&x.Module==p.Module&&x.Legacy==p.Legacy))throw new Exception("지원하지 않는 모듈");
  var sources=Conflicts(p);
  if(sources.Length!=1||Directory.Exists(Folder(p)))throw new Exception("한 개의 구형 설치본만 자동 이전할 수 있습니다.");
  string dll=sources.Single(),dir=Path.GetDirectoryName(dll)!;
  string name=Path.GetFileNameWithoutExtension(dll);
  bool single=Path.GetFileName(dir)=="64bit";
  var from=single?dll:dir;Guard(dir);
  if(new FileInfo(dll).LinkTarget!=null||!single&&Path.GetFileName(dir)!=name)throw new Exception("구형 경로가 올바르지 않습니다.");
  var dest=Path.Combine(Backups,"legacy",p.Module,Guid.NewGuid().ToString("N"));
  Guard(dest);Directory.CreateDirectory(dest);
  var saved=Path.Combine(dest,Path.GetFileName(from));
  var config=Path.Combine(Config,"plugin_config");
  var oldConfig=Path.Combine(config,name);var newConfig=Path.Combine(config,p.Module);
  bool copySettings=name!=p.Module&&Directory.Exists(oldConfig);
  if(copySettings&&Directory.Exists(newConfig))throw new Exception("양쪽 설정 폴더가 모두 있어 수동 비교가 필요합니다.");
  if(Engine.Sha(zip)!=p.Hash)throw new Exception("해시 불일치");
  if(!single)_=Map(dir);
  if(copySettings){Guard(newConfig);_=Map(oldConfig);}
  Idle();
  if(single)File.Move(from,saved);else Directory.Move(from,saved);
  try{
   if(copySettings){Copy(oldConfig,newConfig);if(Directory.Exists(newConfig))Validate(newConfig,Map(oldConfig));}
   Install(p,zip);
  }catch{
   if(single)File.Move(saved,from);else Directory.Move(saved,from);
   if(copySettings&&Directory.Exists(newConfig))Directory.Move(newConfig,Path.Combine(config,"sj-recovery-"+Guid.NewGuid()));
   throw;
  }
 }
}
