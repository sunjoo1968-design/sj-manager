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
    if(Directory.Exists(file.To)){
     foreach(var item in new[]{"LICENSE-wifi-tally-MIT","frontend.txt"})
      File.Move(Path.Combine(file.To,item),Path.Combine(stage,item));
    }else File.Move(file.To,file.From);
   }
   throw;
  }
 }
 internal static void Check(Engine e,string hub,bool bridgeOnly=false){
  if(!e.ObsVersion.StartsWith("33.")||!File.Exists(Path.Combine(e.Root,"bin","64bit","obs.dll")))throw new IOException("OBS 33 설치 경로를 확인하세요.");
  if(Engine.Running||TallyHub.Running)throw new IOException("OBS와 탈리 허브 종료 후 진행하세요.");
  if(!bridgeOnly)Engine.Guard(hub);
  Engine.Guard(Bridge(e));
  if(Conflicts(e).Length>0)
   throw new IOException("기존 브리지 경로를 확인하세요. 중복 설치하지 않습니다.");
  if(Directory.Exists(Bridge(e))&&!HasBridge(e))throw new IOException("기존 브리지 폴더가 불완전합니다. 덮어쓰지 않습니다.");
  if(bridgeOnly)return;
  if(!Path.IsPathFullyQualified(hub)||Path.GetPathRoot(hub)==hub||File.Exists(hub))throw new IOException("허브 전용 폴더를 선택하세요.");
  if(!Vacant(hub))TallyHub.Installed(hub);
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

 // Keep the plugin directory intact. Only the DLL and its manifest belong to the updater.
 internal static string Upgrade(Engine e,string root,Package p,string zipPath,Version? hub,Version? bridge,bool bridgeOnly=false){
  var target=Version.Parse(p.Version);
  if(bridgeOnly){
   if(bridge==null||bridge>target||InspectBridge(e,p).Blocked)throw new IOException("브리지 상태 확인 필요");
  }else if(bridge==null||bridge>=target)return TallyHub.Update(p,zipPath,root,hub??throw new IOException("허브 미연결"));
  Check(e,root,bridgeOnly);
  var dir=Bridge(e);
  if(p.Name!=TallyHub.Name||p.Repo!=Full.Repo||p.Dll.Length!=64||(!bridgeOnly&&(hub==null||TallyHub.Installed(root)!=hub))||
     BridgeVersion(dir)!=bridge)throw new IOException("설치 상태 또는 배포 정보 변경");
  using var gate=new FileStream(Path.Combine(dir,".sj-bridge-update.lock"),FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose);
  using var input=File.OpenRead(zipPath);
  if(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(input))!=p.Hash)throw new InvalidDataException("패키지 검증 실패");
  input.Position=0;
  using var zip=new ZipArchive(input,ZipArchiveMode.Read);
  var backup=Path.Combine(e.Backups,"sj-tally-"+bridge+"-"+Guid.NewGuid().ToString("N"));
  Engine.Guard(backup);
  var stage=Path.Combine(backup,"new");
  string[] files=["sj-tally.dll","data/manifest.json"];
  var changed=new Stack<string>();
  try{
   foreach(var n in files)Write(zip,"plugins/sj-tally/"+n,Path.Combine(stage,n));
   if(BridgeVersion(stage)!=target||Engine.Sha(Path.Combine(stage,files[0]))!=p.Dll)
    throw new InvalidDataException("브리지 버전 또는 해시 불일치");
   Directory.CreateDirectory(Path.Combine(backup,"data"));
   if(BridgeVersion(dir)!=bridge)throw new IOException("브리지 상태 변경");
   foreach(var n in files){
    Check(e,root,bridgeOnly);
    File.Replace(Path.Combine(stage,n),Path.Combine(dir,n),Path.Combine(backup,n));
    changed.Push(n);
   }
   if(BridgeVersion(dir)!=target||Engine.Sha(Path.Combine(dir,files[0]))!=p.Dll)throw new IOException("브리지 확인 실패");
   var hubBackup=!bridgeOnly&&hub<target?TallyHub.Update(p,zipPath,root,hub!):"";
   return backup+" "+hubBackup;
  }catch(Exception error){
   var failed=false;
   foreach(var n in changed){
    try{File.Copy(Path.Combine(backup,n),Path.Combine(dir,n),true);}
    catch{failed=true;}
   }
   throw new IOException((failed?"브리지 수동 복구 필요 · "+backup:"업데이트 중단")+" · "+error.Message,error);
  }finally{
   try{if(Directory.Exists(stage)){Engine.Guard(stage);Directory.Delete(stage,true);}}catch(IOException){}
  }
 }
 internal static void Install(Engine e,string hub,string package,Package p,bool bridgeOnly=false){
  if(p.Name!=Full.Name||p.Repo!=Full.Repo||p.Dll.Length!=64)throw new InvalidDataException("패키지 정보 오류");
  if(InspectBridge(e,p).Blocked)throw new IOException("기존 브리지 설치 경로와 파일을 확인하세요.");
  Check(e,hub,bridgeOnly);
  bool newHub=!bridgeOnly&&Vacant(hub),newBridge=!Directory.Exists(Bridge(e));
  if(bridgeOnly&&!newBridge)throw new IOException("브리지 설치 상태 변경");
  if(!newHub&&!newBridge)return;
  using var input=File.OpenRead(package);
  if(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(input))!=p.Hash)throw new InvalidDataException("설치 파일 SHA-256 불일치");
  input.Position=0;
  using var zip=new ZipArchive(input,ZipArchiveMode.Read);
  var id=Guid.NewGuid().ToString("N");
  string h=hub+".stage-"+id,b=Path.Combine(e.Base,".sj-bridge-"+id);
  var created=new List<string>();
  void Stage(string folder,string name,string source){
   Write(zip,source,Path.Combine(folder,name));
  }
  try{
   if(newHub){
    foreach(var name in HubFiles)Stage(h,name,"hub/"+name);
    Stage(h,"licenses/LICENSE-wifi-tally-MIT","licenses/LICENSE-wifi-tally-MIT");
    Stage(h,"licenses/frontend.txt","licenses/2.57145ae2.chunk.js.LICENSE.txt");
    if(TallyHub.Installed(h)!=Version.Parse(p.Version))throw new InvalidDataException("허브 버전 불일치");
   }
   if(newBridge){
    foreach(var name in new[]{"sj-tally.dll","data/manifest.json"})Stage(b,name,"plugins/sj-tally/"+name);
    Stage(b,"data/bridge-LICENSE","licenses/bridge-LICENSE");
    if(Engine.Sha(Path.Combine(b,"sj-tally.dll"))!=p.Dll||BridgeVersion(b)!=Version.Parse(p.Version))throw new InvalidDataException("브리지 검증 실패");
    Directory.CreateDirectory(e.Plugins);
   }
   Check(e,hub,bridgeOnly);
   if(newBridge){Directory.Move(b,Bridge(e));created.Add(Bridge(e));}
   if(newHub)CommitHub(h,hub);
  }catch{
   if(created.Count>0)Directory.Move(Bridge(e),b);
   throw;
  }finally{
   foreach(var path in newHub?new[]{b,h}:new[]{b}){
    if(!Directory.Exists(path))continue;
    try{Engine.Guard(path);Directory.Delete(path,true);}catch(IOException){}
   }
  }
 }
}

public partial class Manager {
 void InstallTally(string root,bool existing,Package p){
  if(Engine.Running||TallyHub.Running)throw new IOException("OBS와 탈리 허브를 종료한 뒤 설치하세요.");
  if(!engine.ObsVersion.StartsWith("33."))throw new IOException("OBS 33 설치 경로를 확인하세요.");
  if(!existing&&!TallySetup.Vacant(root))throw new IOException("기존 허브 폴더가 불완전합니다. 기존 파일은 유지됩니다. 허브 폴더에서 올바른 경로를 선택하세요.");
  TallySetup.Check(engine,root);
  var target=engine;
  var hadBridge=TallySetup.HasBridge(target);
  Work("SJ-Tally 설치 파일 다운로드 중…",async ()=>{
   var source=await Online.Verified(p,Meter("SJ-Tally "+p.Version));
   try{
    foot.Text="허브 및 브리지 검증 중…";
    await Task.Run(()=>{
     if(TallySetup.Vacant(root)==existing||TallySetup.HasBridge(target)!=hadBridge)
      throw new IOException("설치 상태가 변경되었습니다. 다시 확인하세요.");
     TallySetup.Install(target,root,source,p);
    });
   }finally{File.Delete(source);}
   pref.TallyRoot=root;pref.Save();
   foot.Text="설치 완료 · OBS 시작 후 허브 폴더에서 "+TallySetup.Tray+" 실행";
   if(!existing)OpenDirectory(root);
  });
 }
}
