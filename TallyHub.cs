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
  var path=Path.GetFullPath(Path.Combine(root,Files[1]));
  if(path.Length>=260&&!path.StartsWith(@"\\?\"))
   path=path.StartsWith(@"\\")?@"\\?\UNC\"+path[2..]:@"\\?\"+path;
  var meta=FileVersionInfo.GetVersionInfo(path);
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
 void HubPanel(bool diagnostics=false,List<string>? report=null){
  var p=Target(stable.Single(x=>x.Name==TallyHub.Name));
  var root=string.IsNullOrEmpty(pref.TallyRoot)?TallySetup.DefaultRoot:pref.TallyRoot;
  Version? v=null;
  try{v=TallyHub.Installed(root);}catch(Exception){}
  var info=TallySetup.InspectBridge(engine,p);
  var bridge=info.Version;
  var target=engine;
  var hubNew=v!=null&&v<Version.Parse(p.Version);
  var bridgeNew=info.Present&&bridge<Version.Parse(p.Version);
  var panel=new StackPanel();
  var download=Btn("다운로드",()=>SavePackage(p));
  download.ToolTip="허브와 OBS 브리지가 포함된 통합 ZIP 저장";
  download.IsEnabled=p.Hash.Length==64;
  panel.Children.Add(Pair(Text("SJ-Tally   ·   허브 + OBS 브리지   /   배포 "+p.Version,15,White,true),
   Line(download,Btn("변경내역",()=>Browse(p.Link)),Btn("다시 확인",()=>ShowPage(diagnostics?1:0)))));
  void Component(string name,string status,string path,bool ok,StackPanel buttons){
   var label=name+"   ·   "+status;
   report?.Add(label+"   "+path);
   var text=new StackPanel();
   text.Children.Add(Text(label,14,ok?Green:Gold,true));
   text.Children.Add(Text(path,12,Gray));
   foreach(Button b in buttons.Children)b.Margin=new System.Windows.Thickness(8,0,0,0);
   var row=Pair(text,buttons);
   row.Margin=new System.Windows.Thickness(0,10,0,0);
   panel.Children.Add(row);
  }
  void LinkHub(string path){
   Engine.Guard(path);
   TallyHub.Installed(path);
   pref.TallyRoot=path;pref.Save();ShowPage(0);
  }
  void ChooseParent(){
   var dlg=new OpenFolderDialog{Title="상위 폴더 선택 · 아래에 SJ-Tally\\hub 자동 생성"};
   if(dlg.ShowDialog(this)!=true)return;
   var dest=TallySetup.UnderParent(dlg.FolderName);
   if(!TallySetup.Vacant(dest)){LinkHub(dest);return;}
   if(Confirm($"설치 위치\n{dest}\n하위 폴더를 만들고 설치할까요?"))InstallTally(dest,false,p);
  }
  var hubActions=Line();
  var bridgeActions=Line();
  if(!diagnostics){
   var folder=Btn(v==null?"기존 허브 연결":"허브 폴더 변경",()=>{
    var dlg=new OpenFolderDialog{Title="기존 실행 파일 두 개가 있는 허브 폴더 선택"};
    if(dlg.ShowDialog(this)==true)LinkHub(dlg.FolderName);
   });
   hubActions.Children.Add(folder);
   if(v==null){
    var first=Btn(info.Present?"허브 설치":"최초 설치",ChooseParent,true);
    first.ToolTip="상위 폴더를 선택하면 SJ-Tally\\hub를 자동 생성합니다.";
    if(TallySetup.Vacant(root))hubActions.Children.Add(Btn("지정 경로 설치",()=>{
     if(Confirm($"허브 설치 위치\n{root}\n이 경로에 설치할까요?"))InstallTally(root,false,p);
    }));
    hubActions.Children.Add(first);
   }else{
    hubActions.Children.Add(Btn("폴더 열기",()=>OpenDirectory(root)));
    if(!info.Present&&!info.Blocked)
     bridgeActions.Children.Add(Btn("브리지 설치",()=>InstallTally(root,true,p),true));
    if(hubNew||bridgeNew){
     var parts=hubNew?(bridgeNew?"허브 + 브리지":"허브"):"브리지";
     var update=Btn(parts+" 업데이트",()=>{
      if(!Confirm($"SJ-Tally {parts} → {p.Version}\n{root}\n대상 파일을 백업 후 교체합니다. 설정은 유지됩니다. 계속할까요?"))return;
      Work("SJ-Tally 다운로드 중…",async ()=>{
       var zip=await Online.Verified(p,Meter(p.Name));
       try{
        var backup=await Task.Run(()=>TallySetup.Upgrade(target,root,p,zip,v,info.Present?bridge:null));
        foot.Text=parts+" 업데이트 완료 · 백업 "+backup;
       }finally{File.Delete(zip);}
      });
     },true);
     (bridgeNew?bridgeActions:hubActions).Children.Add(update);
    }
   }
  }
  if(Directory.Exists(TallySetup.Bridge(engine)))
   bridgeActions.Children.Add(Btn("브리지 폴더",()=>OpenDirectory(TallySetup.Bridge(target))));
  Component("SJ-Tally Hub",v==null?"미연결":(hubNew?"업데이트 가능 ":"설치됨 ")+v,
   v==null?"최초 설치 시 상위 폴더 아래에 SJ-Tally\\hub 자동 생성 · 지정 경로 "+root:root,v!=null&&!hubNew,hubActions);
  Component("SJ-Tally OBS 브리지",(bridge==null?"":bridge+" · ")+info.Status,info.Path,info.Present&&!bridgeNew,bridgeActions);
  panel.Children.Add(Text("브리지 표시는 선택한 OBS의 설치 파일 기준입니다. 실제 연결은 허브의 OBS 설정에서 확인하세요.",12,Gray));
  Add(Box(panel,"#23334B",12));
 }
}
