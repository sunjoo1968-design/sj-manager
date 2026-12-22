using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using Microsoft.Win32;
using System.Windows.Controls;

namespace SJ;

internal static class TallyHub {
 internal const string Name="SJ-Tally Hub (PC)";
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
  if(Running)throw new IOException("방송 종료 후 탈리 허브를 종료하세요.");
 }
 internal static string Update(Package p,string zipPath,string root,Version previous,bool reinstall=false){
  Ready();Engine.Guard(root);
  if(p.Name!=Name||p.Repo!="sunjoo1968-design/sj-tally-release"||
     Installed(root)!=previous||(reinstall?previous!=Version.Parse(p.Version):previous>=Version.Parse(p.Version)))throw new IOException("업데이트 대상 또는 파일 검증 실패");
  using var gate=new FileStream(Path.Combine(root,".sj-tally-update.lock"),FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose);
  var backup=Path.Combine(root,"SJ-Backup-"+previous+"-"+Guid.NewGuid().ToString("N"));
  var stage=Path.Combine(backup,"new");
  Directory.CreateDirectory(stage);
  int changed=0;
  var added=new Stack<string>();
  try {
   using var input=File.OpenRead(zipPath);
   if(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(input))!=p.Hash)throw new IOException("허브 파일 SHA-256 불일치");
   input.Position=0;
   using var zip=new ZipArchive(input,ZipArchiveMode.Read);
   {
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
   TallySetup.Fill(zip,root,added);
   return backup;
  } catch(Exception ex){
   foreach(var file in added){try{File.Delete(file);}catch(IOException){}}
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
 void HubPanel(List<string>? report=null,CheckBox? bridgeCheck=null){
  var p=Target(stable.Single(x=>x.Name==TallyHub.Name));
  var root=string.IsNullOrEmpty(pref.TallyRoot)?TallySetup.DefaultRoot:pref.TallyRoot;
  Version? v=null;
  try{v=TallyHub.Installed(root);}catch(Exception){}
  var bp=Target(stable.Single(x=>x.Name==TallySetup.BridgeName));
  var info=TallySetup.InspectBridge(engine,bp);
  var bridge=info.Version;
  void LinkHub(string path){
   Engine.Guard(path);TallyHub.Installed(path);
   pref.TallyRoot=path;pref.Save();ShowPage(0);
  }
  void ChooseParent(){
   var dlg=new OpenFolderDialog{Title="상위 폴더 선택 · 아래에 SJ-Tally\\hub 자동 생성"};
   if(dlg.ShowDialog(this)!=true)return;
   var dest=TallySetup.UnderParent(dlg.FolderName);
   if(!TallySetup.Vacant(dest)){LinkHub(dest);return;}
   InstallTally(dest,p,bp);
  }
  var missing=v!=null&&TallySetup.Missing(root);
  void ChangeHub(){
   if(v==null){ChooseParent();return;}
   if(!Confirm($"SJ-Tally Hub {p.Version}\n{root}\n실행 파일을 백업 후 교체하고 없는 펌웨어만 보충합니다. 계속할까요?"))return;
   Work("허브 다운로드 중…",async ()=>{
    var zip=await Online.Verified(p,Meter(p.Name));
    try{
     var backup=await Task.Run(()=>TallyHub.Update(p,zip,root,v,reinstall:v==Version.Parse(p.Version)));
     foot.Text="허브 설치 완료 · 백업 "+backup;
    }finally{File.Delete(zip);}
   });
  }
  void Component(bool isBridge,string name,Version? version,string path,Package item){
   var cur=version?.ToString()??"—";
   var blocked=isBridge&&info.Blocked;
   var held=isBridge&&pref.Hold.Contains(item.Name);
   var action=blocked?"확인 필요":held?"버전 고정":DeckAction(cur,item.Version);
   if(isBridge&&action=="상위 버전"&&!pref.Latest&&File.Exists(Metadata(item)))action="안정판 복귀";
   var ok=action=="재설치";
   var status=blocked?"확인 필요":ok?"설치됨":version==null?"미설치":action;
   var detail=isBridge?info.Status:status;
   if(!isBridge&&missing){detail+=" · 펌웨어 누락";ok=false;status=detail;}
   report?.Add($"{name}   {cur}   {detail}   {path}");
   var controls=Line();
   var first=QuickButton(controls,action,()=>{
    if(isBridge)Install([item]);else ChangeHub();
   },action is "설치" or "업데이트");
   first.IsEnabled=!blocked&&!held&&action!="상위 버전"&&item.Hash.Length==64&&
    (isBridge?!Engine.Running&&engine.ObsVersion.StartsWith("33."):!TallyHub.Running);
   first.ToolTip=blocked?info.Status:isBridge?"OBS 종료 후 브리지만 설치":version==null?"상위 폴더 선택 · 브리지 함께 설치 선택 가능":"허브 종료 후 설치 · 기존 펌웨어 보존";
   ToolTipService.SetShowOnDisabled(first,true);
   var download=QuickButton(controls,"다운로드",()=>SavePackage(item));
   download.IsEnabled=item.Hash.Length==64;
   download.ToolTip=name+" 전용 ZIP 저장";
   QuickButton(controls,"변경내역",()=>Notes(item,cur,false,name));
   var label=version==null?status:"설치 "+cur+(ok?"":"   ·   "+status);
   ProductCard(isBridge?"SJ-Tally   ·   OBS 브리지":"SJ-Tally   ·   Hub",label,item.Version,ok,controls,
    detail+"\n"+path,report!=null||blocked?detail+" · "+path:null,isBridge?bridgeCheck:null);
  }
  Component(false,"SJ-Tally Hub",v,root,p);
  Component(true,"SJ-Tally OBS 브리지",bridge,info.Path,bp);
  if(bridge!=null&&v!=null&&(bridge.Major!=v.Major||bridge.Minor!=v.Minor))
   Add(Text("허브와 브리지의 주 버전 또는 부 버전이 다릅니다. Native 기능 호환성을 확인하세요.",13,Gold));

  if(report!=null)return;
  var folders=Line();
  QuickButton(folders,v==null?"기존 연결":"폴더 변경",()=>{
   var dlg=new OpenFolderDialog{Title="기존 실행 파일 두 개가 있는 허브 폴더 선택"};
   if(dlg.ShowDialog(this)==true)LinkHub(dlg.FolderName);
  });
  if(v!=null)QuickButton(folders,"폴더 열기",()=>OpenDirectory(root));
  else if(TallySetup.Vacant(root))QuickButton(folders,"경로 설치",()=>{
   InstallTally(root,p,bp);
  });
  var pathLabel=Text("Hub 경로   ·   "+root,13,Gray);
  pathLabel.TextWrapping=System.Windows.TextWrapping.NoWrap;
  pathLabel.TextTrimming=System.Windows.TextTrimming.CharacterEllipsis;
  pathLabel.ToolTip=root;
  Add(Box(Pair(pathLabel,folders),"#23334B",12));
 }
}
