using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using Microsoft.Win32;
using System.Windows.Controls;

namespace SJ;

internal static class TallyHub {
 internal const string Name="SJ-Tally Hub";
 static readonly string[] Files=["vtally-server-obs.exe","vtally-web-obs.exe"];
 internal static bool Running {
  get {
   foreach(var name in new[]{"vtally-web-obs","vtally-server-obs","vtally-web","vtally-server"}){
    var list=Process.GetProcessesByName(name);
    foreach(var proc in list)proc.Dispose();
    if(list.Length>0)return true;
   }
   return false;
  }
 }
 internal static Version Installed(string root){
  if(!Path.IsPathFullyQualified(root)||!Directory.Exists(root)||new DirectoryInfo(root).Attributes.HasFlag(FileAttributes.ReparsePoint))
   throw new IOException("기존 허브 폴더를 선택하세요.");
  foreach(var name in Files){
   var f=new FileInfo(Path.Combine(root,name));
   if(!f.Exists||f.Attributes.HasFlag(FileAttributes.ReparsePoint))throw new IOException("두 실행 파일이 있는 기존 hub 폴더를 선택하세요.");
  }
  var meta=FileVersionInfo.GetVersionInfo(Path.Combine(root,Files[1]));
  if(meta.FileMajorPart<1)throw new IOException("허브 버전을 확인할 수 없습니다.");
  return new Version(meta.FileMajorPart,meta.FileMinorPart,meta.FileBuildPart);
 }
 static void Ready(){
  if(Engine.Running||Running)throw new IOException("방송 종료 후 OBS와 탈리 허브를 종료하세요.");
 }
 internal static string Update(Package p,string zipPath,string root,Version previous){
  Ready();
  if(p.Name!=Name||p.Repo!="sunjoo1968-design/sj-tally-release"||Engine.Sha(zipPath)!=p.Hash||
     Installed(root)!=previous||previous>=Version.Parse(p.Version))throw new IOException("업데이트 대상 또는 파일 검증 실패");
  using var gate=new FileStream(Path.Combine(root,".sj-tally-update.lock"),FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose);
  var backup=Path.Combine(root,"SJ-Backup-"+previous+"-"+Guid.NewGuid().ToString("N"));
  var stage=Path.Combine(backup,"new");
  Directory.CreateDirectory(stage);
  int changed=0;
  try {
   using(var zip=ZipFile.OpenRead(zipPath)){
    foreach(var name in Files){
     var e=zip.Entries.Single(x=>x.FullName=="hub/"+name);
     if(e.Length is <=0 or >268435456)throw new InvalidDataException(name);
     e.ExtractToFile(Path.Combine(stage,name));
    }
   }
   if(Installed(stage)!=Version.Parse(p.Version))throw new InvalidDataException("허브 버전 불일치");
   var hashes=Files.Select(n=>Engine.Sha(Path.Combine(stage,n))).ToArray();
   if(Installed(root)!=previous)throw new IOException("설치 상태 변경");
   foreach(var name in Files){
    Ready();
    File.Replace(Path.Combine(stage,name),Path.Combine(root,name),Path.Combine(backup,name));
    changed++;
    if(Engine.Sha(Path.Combine(root,name))!=hashes[changed-1])throw new IOException(name);
   }
   return backup;
  } catch(Exception ex){
   for(int i=changed-1;i>=0;i--){
    var n=Files[i];
    try{File.Copy(Path.Combine(backup,n),Path.Combine(root,n),true);}
    catch(Exception restore){throw new IOException("수동 복구 필요 · "+backup,restore);}
   }
   throw new IOException("허브 업데이트 중단 · "+ex.Message,ex);
  } finally {
   try{foreach(var n in Files)File.Delete(Path.Combine(stage,n));Directory.Delete(stage);}catch(IOException){}
  }
 }
}

public partial class Manager {
 void HubPanel(){
  var p=Target(stable.Single(x=>x.Name==TallyHub.Name));
  var root=string.IsNullOrEmpty(pref.TallyRoot)?TallySetup.DefaultRoot:pref.TallyRoot;
  Version? v=null;
  try{v=TallyHub.Installed(root);}catch(Exception){}
  Version? bridge=null;
  try{bridge=TallySetup.BridgeVersion(TallySetup.Bridge(engine));}catch(Exception){}
  var title=new StackPanel();
  title.Children.Add(Text(p.Name+"   ·   "+(v==null?"허브 미연결":"설치 "+v)+"   /   배포 "+p.Version,15,White,true));
  title.Children.Add(Text((bridge!=null?"브리지 "+bridge:TallySetup.HasBridge(engine)?"브리지 확인 필요":"브리지 미설치")+"   ·   "+root,12,Gray));
  var folder=Btn(v==null?"설치 경로 선택":"허브 폴더",()=>{
   var dlg=new OpenFolderDialog{Title=v==null?"새로 설치할 빈 폴더 또는 기존 허브 폴더 선택":"기존 허브 폴더 선택"};
   if(dlg.ShowDialog(this)!=true)return;
   Engine.Guard(dlg.FolderName);
   if(v!=null||!TallySetup.Vacant(dlg.FolderName))TallyHub.Installed(dlg.FolderName);
   pref.TallyRoot=dlg.FolderName;pref.Save();ShowPage(0);
  });
  var hubNew=v!=null&&v<Version.Parse(p.Version);
  var bridgeNew=bridge!=null&&bridge<Version.Parse(p.Version);
  var newer=v!=null&&(hubNew||bridgeNew);
  var parts=hubNew?(bridgeNew?"허브 + 브리지":"허브"):"브리지";
  var target=engine;
  var update=Btn(v==null?"경로 필요":newer?(bridgeNew&&!hubNew?"브리지 업데이트":"업데이트"):v==Version.Parse(p.Version)?"최신":"상위 버전",()=>{
   if(v==null||!Confirm($"SJ-Tally {parts} → {p.Version}\n{root}\n업데이트 대상 파일을 백업 후 교체합니다. 설정 파일은 유지됩니다. 계속할까요?"))return;
   Work("SJ-Tally 다운로드 중…",async ()=>{
    var zip=await Online.Verified(p,Meter(p.Name));
    try{
     var backup=await Task.Run(()=>TallySetup.Upgrade(target,root,p,zip,v,bridge));
     foot.Text=parts+" 업데이트 완료 · 백업 "+backup;
    }finally{File.Delete(zip);}
   });
  },newer);
  update.IsEnabled=newer;
  var actions=Line(folder);
  if(v==null||!TallySetup.HasBridge(engine))
   actions.Children.Add(Btn(v==null?(TallySetup.HasBridge(engine)?"허브 설치":"최초 설치"):"브리지 설치",()=>InstallTally(root,v!=null),true));
  if(v!=null){
   actions.Children.Add(update);
   actions.Children.Add(Btn("폴더 열기",()=>OpenDirectory(root)));
  }
  actions.Children.Add(Btn("변경내역",()=>Browse(p.Link)));
  Add(Box(Pair(title,actions),"#23334B",12));
 }
}
