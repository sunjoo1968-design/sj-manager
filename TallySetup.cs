using System.Windows.Controls;
using System.IO;
using System.IO.Compression;

namespace SJ;
internal static class TallySetup {
 internal static readonly Package Full=Package.Catalog().Single(p=>p.Name==TallyHub.Name);
 internal static string DefaultRoot=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"SunjooAn","SJ-Tally","hub");
 internal static string Bridge(Engine engine)=>Path.Combine(engine.Plugins,"sj-tally");
 internal const string Tray="vtally-web-obs.exe";
 internal static bool HasBridge(Engine e)=>File.Exists(Path.Combine(Bridge(e),"sj-tally.dll"));
 static readonly string[] HubFiles=[Tray,"vtally-server-obs.exe","D3DCompiler_47_cor3.dll","PenImc_cor3.dll","PresentationNative_cor3.dll","vcruntime140_cor3.dll","wpfgfx_cor3.dll"];
 internal static string UnderParent(string parent){
  if(!Path.IsPathFullyQualified(parent)||!Directory.Exists(parent))throw new IOException("설치할 상위 폴더를 선택하세요.");
  var dest=Path.Combine(Path.GetFullPath(parent),"SJ-Tally","hub");
  Engine.Guard(dest);
  if(File.Exists(Path.GetDirectoryName(dest))||File.Exists(dest))throw new IOException("설치 경로에 같은 이름의 파일이 있습니다.");
  if(!Vacant(dest))TallyHub.Installed(dest);
  return dest;
 }
 internal record BridgeInfo(string Status,string Path,Version? Version=null,bool Blocked=false){
  public bool Present=>Version!=null&&!Blocked;
 }
 internal static string[] Conflicts(Engine e){
  var module=new Package("SJ-Tally","sj-tally","obs-tally-bridge","","","","","","");
  var legacy=Path.Combine(e.Plugins,"obs-tally-bridge");
  return e.Conflicts(module).Concat(Directory.Exists(legacy)?new[]{legacy}:Array.Empty<string>()).ToArray();
 }
 internal static BridgeInfo InspectBridge(Engine e,Package p){
  var dir=Bridge(e);
  var dll=Path.Combine(dir,"sj-tally.dll");
  try{
   Engine.Guard(dir);
   var conflicts=Conflicts(e);
   if(conflicts.Length>0)return new("이전 또는 중복 경로 확인",string.Join(" · ",conflicts.Append(dll)),null,true);
   if(!HasBridge(e)){
    if(Directory.Exists(dir)||File.Exists(dir))return new("설치 불완전 · DLL 없음",dll,null,true);
    return new("미설치",dll);
   }
   var version=BridgeVersion(dir);
   if(new FileInfo(dll).Length>268435456||!Engine.ValidModule(File.ReadAllBytes(dll)))return new("DLL 손상",dll,version,true);
   var target=Version.Parse(p.Version);
   if(version!=target)return new(version<target?"설치됨 · 업데이트 가능":"설치됨 · 상위 버전",dll,version);
   if(p.Dll.Length!=64||Engine.Sha(dll)!=p.Dll)return new("확인 필요 · DLL 해시 불일치",dll,version,true);
   return new("설치됨 · 파일 검증 완료",dll,version);
  }catch(Exception ex){
   return new("확인 필요 · "+(ex is System.Text.Json.JsonException or KeyNotFoundException or FormatException?"매니페스트 오류":ex.Message),dll,null,true);
  }
 }
 internal static bool Vacant(string path)=>!Directory.Exists(path)||!Directory.EnumerateFileSystemEntries(path).Any();
 static void CommitHub(string stage,string target){
  if(!Directory.Exists(target)){Directory.Move(stage,target);return;}
  Engine.Guard(target);
  if(!Vacant(target))throw new IOException("빈 폴더를 선택하세요.");
  var moved=new Stack<(string From,string To)>();
  try{
   foreach(var entry in Directory.GetFileSystemEntries(stage)){
    var dest=Path.Combine(target,Path.GetFileName(entry));
    if(Directory.Exists(entry))Directory.Move(entry,dest);else File.Move(entry,dest);
    moved.Push((entry,dest));
   }
  }catch{
   foreach(var file in moved){
    if(Directory.Exists(file.To))Directory.Move(file.To,file.From);else File.Move(file.To,file.From);
   }
   throw;
  }
 }
 static void Write(ZipArchive zip,string source,string dest){
  var entry=zip.Entries.Single(e=>e.FullName==source);
  if(entry.Length is <=0 or >268435456)throw new InvalidDataException(source);
  Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
  entry.ExtractToFile(dest);
 }
 internal static Version BridgeVersion(string dir){
  var manifest=Path.Combine(dir,"data","manifest.json");
  Engine.Guard(Path.Combine(dir,"data"));
  foreach(var path in new[]{manifest,Path.Combine(dir,"sj-tally.dll")}){
   var f=new FileInfo(path);
   if(!f.Exists||f.Attributes.HasFlag(FileAttributes.ReparsePoint))throw new IOException("브리지 파일 확인 필요");
  }
  using var json=System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(manifest));
  var m=json.RootElement;
  if(m.GetProperty("name").GetString()!="sj-tally"||m.GetProperty("id").GetString()!="com.sunjoo.obs-link.obs-tally-bridge")
   throw new IOException("다른 브리지입니다. 경로를 확인하세요.");
  return Version.Parse(m.GetProperty("version").GetString()!);
 }

 internal const string BridgeName="SJ-Tally Bridge";
 internal static readonly string[] Firmware=[
  "ESP8266_vTally_Listener.bin","NodeMCU_V3_vTally_Listener.bin","esptool.exe",
  "legacy-nodemcu/init.lua","legacy-nodemcu/my-app.lc","legacy-nodemcu/my-led.lc",
  "legacy-nodemcu/my-log-buffer.lc","legacy-nodemcu/my-log.lc","legacy-nodemcu/my-settings.lc",
  "legacy-nodemcu/my-tally.lc","legacy-nodemcu/my-wifi.lc",
  "legacy-nodemcu/nodemcu-3.0-master_20200610-cfe68233-float.bin","legacy-nodemcu/tally-settings.ini.example"];
 internal static bool Missing(string root)=>Firmware.Any(n=>!File.Exists(Path.Combine(root,"firmware",n)));
 // Publish complete files without overwriting user firmware, including files created during installation.
 internal static void Fill(ZipArchive zip,string root,Stack<string> added){
  foreach(var name in Firmware){
   var path=Path.Combine(root,"firmware",name);
   Engine.Guard(path);
   if(File.Exists(path))continue;
   var temp=path+"."+Guid.NewGuid().ToString("N")+".part";
   try{
    Write(zip,"hub/firmware/"+name,temp);
    Engine.Guard(path);
    File.Move(temp,path);
    added.Push(path);
   }finally{File.Delete(temp);}
  }
 }
 internal static void InstallHub(string hub,string package,Package p){
  if(p.Name!=Full.Name||p.Repo!=Full.Repo)throw new InvalidDataException("허브 패키지 정보 오류");
  if(TallyHub.Running||!Path.IsPathFullyQualified(hub)||Path.GetPathRoot(hub)==hub||File.Exists(hub)||!Vacant(hub))
   throw new IOException("허브 종료 후 빈 설치 경로를 확인하세요.");
  Engine.Guard(hub);
  using var input=File.OpenRead(package);
  if(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(input))!=p.Hash)throw new InvalidDataException("설치 파일 SHA-256 불일치");
  input.Position=0;
  using var zip=new ZipArchive(input,ZipArchiveMode.Read);
  var h=hub+".stage-"+Guid.NewGuid().ToString("N");
  try{
   foreach(var name in HubFiles)Write(zip,"hub/"+name,Path.Combine(h,name));
   foreach(var file in new[]{"LICENSE-wifi-tally-MIT","frontend.txt"})Write(zip,"licenses/"+file,Path.Combine(h,"licenses",file));
   Fill(zip,h,new());
   if(TallyHub.Installed(h)!=Version.Parse(p.Version)||TallyHub.Running)throw new InvalidDataException("허브 버전 또는 실행 상태 확인 필요");
   Engine.Guard(hub);
   CommitHub(h,hub);
  }finally{if(Directory.Exists(h)){Engine.Guard(h);Directory.Delete(h,true);}}
 }
}
public partial class Manager {
 void InstallTally(string root,Package p,Package bridge){
  if(TallyHub.Running)throw new IOException("탈리 허브 종료 후 설치하세요.");
  var target=engine;
  var state=TallySetup.InspectBridge(target,bridge);
  var dialog=Modal("SJ-Tally 설치",670,420);
  var stack=new StackPanel{Margin=new System.Windows.Thickness(28)};
  stack.Children.Add(Text("Hub 설치 위치",18,White,true));
  stack.Children.Add(Text(root));
  var include=Check("OBS 브리지도 함께 설치 (별도 다운로드)",true,_=>{});
  include.Margin=new System.Windows.Thickness(0,24,0,16);
  if(state.Status=="미설치"&&!pref.Hold.Contains(bridge.Name)){
   include.IsEnabled=!Engine.Running&&target.ObsVersion.StartsWith("33.");
   include.IsChecked=include.IsEnabled;
   stack.Children.Add(include);
   stack.Children.Add(Text(include.IsEnabled?state.Path:"OBS 33 종료 후 브리지 카드에서 설치할 수 있습니다.",13,Gray));
  }else{
   include.IsChecked=false;
   stack.Children.Add(Text("OBS 브리지 · "+state.Status+" · 기존 파일 유지",13,Gray));
  }
  stack.Children.Add(Text("리스너 펌웨어 파일을 PC에 설치합니다. 장비에는 기록하지 않습니다.",13,Gray));
  stack.Children.Add(Line(Btn("설치",()=>dialog.DialogResult=true,true),Btn("취소",()=>dialog.Close())));
  dialog.Content=stack;
  if(dialog.ShowDialog()!=true)return;
  var both=include.IsChecked==true;
  Work("허브 설치 파일 다운로드 중…",async ()=>{
   var source=await Online.Verified(p,Meter("SJ-Tally Hub"));
   try{await Task.Run(()=>TallySetup.InstallHub(root,source,p));}finally{File.Delete(source);}
   pref.TallyRoot=root;pref.Save();
   if(both){
    try{
     var file=await Fetch(bridge);
     try{await Task.Run(()=>{
      if(TallySetup.InspectBridge(target,bridge).Status!="미설치")throw new IOException("브리지 상태 변경");
      target.Install(bridge,file);
     });}finally{File.Delete(file);}
    }catch(Exception ex){throw new IOException("허브 설치 완료 · 브리지는 별도 설치하세요. "+ex.Message,ex);}
   }
   foot.Text="설치 완료 · "+TallySetup.Tray+" 실행";
   OpenDirectory(root);
  });
 }
}
