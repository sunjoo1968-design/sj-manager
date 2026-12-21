using System.IO;
using System.IO.Compression;
using Microsoft.Win32;

namespace SJ;
internal static class TallySetup {
 internal const string Digest="988C49AC99B53026D1B64651C3DFBA95E114058EC773A336804C029AC0DA0810";
 internal static string DefaultRoot=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"SunjooAn","SJ-Tally","hub");
 internal static string Bridge(Engine engine)=>Path.Combine(engine.Plugins,"sj-tally");
 internal const string Tray="vtally-web-obs.exe";
 internal static bool HasBridge(Engine e)=>File.Exists(Path.Combine(Bridge(e),"sj-tally.dll"));
 static readonly string[] HubFiles=[Tray,"vtally-server-obs.exe","D3DCompiler_47_cor3.dll","PenImc_cor3.dll","PresentationNative_cor3.dll","vcruntime140_cor3.dll","wpfgfx_cor3.dll"];
 static void Check(Engine e,string hub){
  if(!e.ObsVersion.StartsWith("33.")||!File.Exists(Path.Combine(e.Root,"bin","64bit","obs.dll")))throw new IOException("OBS 33 설치 경로를 확인하세요.");
  if(Engine.Running||TallyHub.Running)throw new IOException("OBS와 탈리 허브 종료 후 진행하세요.");
  Engine.Guard(hub);Engine.Guard(Bridge(e));
  var module=new Package("SJ-Tally","sj-tally","obs-tally-bridge","","","","","","");
  if(e.Conflicts(module).Length>0||Directory.Exists(Path.Combine(e.Plugins,"obs-tally-bridge")))
   throw new IOException("기존 브리지 경로를 확인하세요. 중복 설치하지 않습니다.");
  if(Directory.Exists(Bridge(e))&&!HasBridge(e))throw new IOException("기존 브리지 폴더가 불완전합니다. 덮어쓰지 않습니다.");
  if(Directory.Exists(hub))TallyHub.Installed(hub);
 }
 static void Write(ZipArchive zip,string source,string dest){
  var entry=zip.Entries.Single(e=>e.FullName==source);
  if(entry.Length is <=0 or >268435456)throw new InvalidDataException(source);
  Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
  entry.ExtractToFile(dest);
 }
 internal static void Install(Engine e,string hub,string package,string digest){
  Check(e,hub);
  bool newHub=!Directory.Exists(hub),newBridge=!Directory.Exists(Bridge(e));
  if(!newHub&&!newBridge)return;
  using var input=File.OpenRead(package);
  if(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(input))!=digest)throw new InvalidDataException("설치 파일 SHA-256 불일치");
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
    if(TallyHub.Installed(h)!=new Version(1,9,1))throw new InvalidDataException("허브 버전 불일치");
   }
   if(newBridge){
    foreach(var name in new[]{"sj-tally.dll","data/manifest.json"})Stage(b,name,"plugins/sj-tally/"+name);
    Stage(b,"data/bridge-LICENSE","licenses/bridge-LICENSE");
    if(Engine.Sha(Path.Combine(b,"sj-tally.dll"))!="3E0BFE1C5E422940372AC321D75FCFB4CD748105A743823148D9570E54DB0F28")throw new InvalidDataException("브리지 검증 실패");
    Directory.CreateDirectory(e.Plugins);
   }
   Check(e,hub);
   if(newBridge){Directory.Move(b,Bridge(e));created.Add(Bridge(e));}
   if(newHub)Directory.Move(h,hub);
  }catch{
   if(created.Count>0)Directory.Move(Bridge(e),b);
   throw;
  }finally{
   foreach(var path in new[]{b,h}){
    if(!Directory.Exists(path))continue;
    try{Engine.Guard(path);Directory.Delete(path,true);}catch(IOException){}
   }
  }
 }
}

public partial class Manager {
 void InstallTally(string root,bool existing){
  if(Engine.Running||TallyHub.Running)throw new IOException("OBS와 탈리 허브를 종료한 뒤 설치하세요.");
  if(!engine.ObsVersion.StartsWith("33."))throw new IOException("OBS 33 설치 경로를 확인하세요.");
  if(!existing&&Directory.Exists(root))throw new IOException("기존 허브 폴더가 불완전합니다. 기존 파일은 유지됩니다. 허브 폴더에서 올바른 경로를 선택하세요.");
  var details=existing?"기존 허브 유지":"새 허브 위치 · "+root+"\n다른 위치에 기존 허브가 있다면 취소 후 허브 폴더를 선택하세요.";
  if(!Confirm(details+"\nOBS 브리지 · "+TallySetup.Bridge(engine)+"\n기존 파일과 설정은 유지하고 없는 구성 요소만 설치합니다.\n\nSJ-Tally 1.9.1 전체 ZIP을 선택할까요?"))return;
  const string asset="SJ-Tally-v1.9.1-OBS33-win64-sj1.zip";
  var dlg=new OpenFileDialog{Title="SJ-Tally 전체 설치 ZIP 선택 · "+asset,Filter="SJ-Tally ZIP|*.zip"};
  var downloads=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads");
  if(Directory.Exists(downloads))dlg.InitialDirectory=downloads;
  if(!File.Exists(Path.Combine(downloads,asset))&&Confirm("전체 ZIP이 없으면 GitHub 다운로드를 열까요? 비공개 저장소 권한이 필요합니다.\n이미 보유한 ZIP을 사용하려면 아니요를 누르세요."))
   Browse("https://github.com/sunjoo1968-design/OBS-tally/releases/download/obs-link-tally-v1.9.1-sj1/"+asset);
  if(dlg.ShowDialog(this)!=true)return;
  var source=dlg.FileName;
  Work("SJ-Tally 설치 파일 검증 중…",async ()=>{
   await Task.Run(()=>TallySetup.Install(engine,root,source,TallySetup.Digest));
   pref.TallyRoot=root;pref.Save();
   foot.Text="설치 완료 · OBS 시작 후 허브 폴더에서 "+TallySetup.Tray+" 실행";
   OpenDirectory(root);
  });
 }
}
