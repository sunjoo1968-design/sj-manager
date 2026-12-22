using System.IO;
using System.Text;
using System.Diagnostics;
using System.Text.Json;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace SJ;
public partial class Manager {
 readonly ProgressBar progress=new(){Minimum=0,Maximum=100,Height=5,Foreground=ColorOf(Blue),Visibility=Visibility.Collapsed};
 readonly List<string> results=new();
 static void OpenDirectory(string path){
  if(!Directory.Exists(path))throw new Exception("아직 생성되지 않은 폴더입니다.\n"+path);
  Browse(path);
 }
 IProgress<double> Meter(string label){
  progress.Visibility=Visibility.Visible;progress.Value=0;
  foot.Text=label+" · 연결 중";
  return new Progress<double>(value=>{if(busy){progress.Value=Math.Clamp(value*100,0,100);foot.Text=$"{label}   {value:P0}";}});
 }
 internal string Cache {get;set;}=Path.Combine(Preferences.Home,"stable");
 string Metadata(Package p)=>Path.Combine(Cache,p.Module+".json.dpapi");
 string Payload(Package p)=>Path.Combine(Cache,p.Module+"-"+p.Hash+".zip");
 Package Approved(Package seed){
  try{
   var bytes=ProtectedData.Unprotect(File.ReadAllBytes(Metadata(seed)),Encoding.UTF8.GetBytes(seed.Module),DataProtectionScope.CurrentUser);
   var p=JsonSerializer.Deserialize<Package>(bytes)!;
   if(p.Module==seed.Module&&p.Name==seed.Name&&p.Repo==seed.Repo&&p.Legacy==seed.Legacy&&
    Version.TryParse(p.Version,out _)&&p.Tag==seed.Tag.Replace(seed.Version,p.Version)&&p.Asset==seed.Asset.Replace(seed.Version,p.Version)
    &&System.Text.RegularExpressions.Regex.IsMatch(p.Hash,"^[0-9A-F]{64}$"))return p;
  }catch(Exception ex)when(ex is FileNotFoundException or DirectoryNotFoundException){return seed;}
  throw new Exception("보관한 안정판 정보를 확인하세요.");
 }
 internal async Task<string> Fetch(Package p){
  if(!pref.Latest&&File.Exists(Metadata(p))){
   var cache=Payload(p);
   if(!File.Exists(cache)||Engine.Sha(cache)!=p.Hash)throw new Exception("보관한 안정판이 없거나 손상됐습니다. 안정판을 다시 지정하세요.");
   var tmp=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".zip");File.Copy(cache,tmp);return tmp;
  }
  return await Online.Verified(p,Meter(p.Name+" 다운로드"));
 }
 internal void StoreStable(Package chosen,string file){
      Directory.CreateDirectory(Cache);
      var payload=Payload(chosen);File.Copy(file,payload+".tmp",true);
      if(Engine.Sha(payload+".tmp")!=chosen.Hash)throw new Exception("저장 오류");
      File.Move(payload+".tmp",payload,true);
      File.WriteAllBytes(Metadata(chosen)+".tmp",ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(chosen),Encoding.UTF8.GetBytes(chosen.Module),DataProtectionScope.CurrentUser));
      File.Move(Metadata(chosen)+".tmp",Metadata(chosen),true);
 }
 void ManageStable(){
  var box=new StackPanel();var w=Modal("방송 안정판 지정",780,580);
  box.Children.Add(Box(Text("설치와 별도로 검증한 ZIP을 이 Windows 사용자 계정에 보관합니다.\n설정에서 최신 정식판 사용을 해제하면 지정한 버전을 사용합니다. 상위 버전은 자동으로 낮추지 않습니다.",14,Gray)));
  foreach(var seed in stable.Where(x=>x.Native)){
   var chosen=online.GetValueOrDefault(seed.Name,seed);
   string label;
   try{label=File.Exists(Metadata(seed))?"지정 "+Approved(seed).Version:"내장 "+seed.Version;}catch{label="다시 지정 필요";}
   var mark=Btn("v"+chosen.Version+" 지정",()=>{
    if(!Confirm(chosen.Name+" v"+chosen.Version+"을 방송 안정판으로 지정할까요?"))return;
    w.Close();
    Work("안정판 검증 중",async ()=>{
     var file=await Online.Verified(chosen,Meter(chosen.Name));
     try{
      StoreStable(chosen,file);
      foot.Text=chosen.Name+" v"+chosen.Version+" 방송 안정판 저장 완료";
     }finally{File.Delete(file);}
    });
   },true);
   var reset=Btn("지정 해제",()=>{if(Confirm(seed.Name+" 안정판 지정을 해제할까요?")){File.Delete(Metadata(seed));w.Close();ShowPage(page);}});
   reset.IsEnabled=File.Exists(Metadata(seed));mark.IsEnabled=chosen.Hash.Length==64;
   box.Children.Add(Box(Pair(Text(seed.Name+"     "+label),Line(mark,reset)),Pane,10));
  }
  w.Content=new ScrollViewer{Content=box,Margin=new Thickness(18),VerticalScrollBarVisibility=ScrollBarVisibility.Auto};w.ShowDialog();
 }
 record BackupChoice(string Label,bool Usable,Action Restore);
 void BackupRow(string title,BackupChoice[] choices,Button backup){
  BackupChoice? selected=choices.FirstOrDefault(c=>c.Usable);
  var restore=Btn("복구",()=>selected?.Restore());
  restore.IsEnabled=selected!=null&&!Engine.Running;
  var menu=new ContextMenu{Background=ColorOf(Pane),Foreground=ColorOf(White),MaxHeight=285,
   Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom};
  var picker=Btn("",()=>menu.IsOpen=true);
  picker.Width=260;picker.FontSize=13;picker.Padding=new Thickness(7,8,7,8);
  picker.IsEnabled=choices.Length>0;
  menu.PlacementTarget=picker;
  void Refresh()=>picker.Content=choices.Length==0?"백업 없음":(selected?.Label??"보관 전용")+"    ▾";
  Refresh();
  picker.Click+=(_,_)=>{if(menu.IsOpen)menu.Focus();};
  foreach(var choice in choices){
   var item=new MenuItem{Header=choice.Label+(choice.Usable?"":"   ·   DLL 없음"),IsEnabled=choice.Usable,
    Foreground=ColorOf(White),Background=ColorOf(Pane),Padding=new Thickness(10,7,10,7)};
   item.Click+=(_,_)=>{selected=choice;Refresh();};
   menu.Items.Add(item);
  }
  Add(Box(Pair(Text(title+"   ("+choices.Length+")",14,White,true),Line(picker,restore,backup)),Pane,8));
 }
 void ConfigPanel(string kind,string title){
  var backup=Btn("지금 백업",()=>Work(title+" 백업 중…",async ()=>{await Task.Run(()=>engine.BackupSettings(kind));foot.Text=title+" 백업 완료";}));
  backup.IsEnabled=!Engine.Running&&Directory.Exists(Path.Combine(engine.Basic,kind));
  var files=Directory.Exists(engine.Archive)?Directory.GetFiles(engine.Archive,kind+"-*.sjbak"):[];
  var choices=files.OrderByDescending(File.GetLastWriteTime).Select(path=>{
   var date=File.GetLastWriteTime(path).ToString("yyyy-MM-dd  HH:mm:ss");
   return new BackupChoice(date,true,()=>{
    if(Confirm($"현재 {title} 전체를 먼저 백업한 뒤 {date} 시점으로 교체합니다. 진행할까요?"))
     Work("복구 중…",async ()=>{await Task.Run(()=>engine.RestoreSettings(kind,path));foot.Text=title+" 복구 완료";});
   });
  }).ToArray();
  BackupRow(title,choices,backup);
 }
 void Migrate(Package p,string from){
  if(!Confirm($"OBS 종료 상태에서 구형 설치본을 보관하고 새 모듈을 설치합니다.\n\n{from}\n→ {engine.Folder(p)}\n\n기존 설정은 복사하며 양쪽에 설정이 있으면 중단합니다. 진행할까요?"))return;
  Work("구형 경로 이전 중",async ()=>{
   var zip=await Fetch(p);
   try{await Task.Run(()=>engine.Migrate(p,zip));foot.Text=p.Name+" 이전 완료 · 원본은 SJ-Manager-Backups 아래 legacy에 보관했습니다.";}
   finally{File.Delete(zip);}
  });
 }
 Window Modal(string title,int width=740,int height=600)=>new(){
  Owner=this,Title=title+"   ·   SunjooAn v0.2.14",Background=Background,Width=width,Height=height,
  MinWidth=660,MinHeight=420,WindowStartupLocation=WindowStartupLocation.CenterOwner,FontFamily=FontFamily,FontSize=14
 };
 void Notes(Package p,string current,bool allow,string? title=null){
  title??=p.Name;
  var w=Modal(title+" 변경 내용");
  var panel=new DockPanel{Margin=new Thickness(22),Background=Background};
  var head=new StackPanel();
  head.Children.Add(Text(title,24,White,true));
  var date=p.Date;
  if(date==""&&stable.Any(x=>x.Name==p.Name&&x.Version==p.Version))date=p.Name switch{
   "SJ-Controller"=>"2026-12-16","SJ-Multiview"=>"2026-12-17",
   "SJ-Audio Router" or "SJ-Media Cue" or "SJ-DSK" or "SJ-Controller Pro"=>"2026-12-18",_=>"2026-12-15"};
  head.Children.Add(Box(Text($"설치   {current}      →      대상   {p.Version}       {date}",14,Green,true)));
  DockPanel.SetDock(head,Dock.Top);panel.Children.Add(head);
  var content=Text("",15);content.LineHeight=26;
  var scrollbox=new ScrollViewer{Content=content,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Margin=new Thickness(4,8,4,18)};
  var entries=Online.Entries(p,Online.Included.GetValueOrDefault(p.Name,""));
  var local=entries.FirstOrDefault(s=>s.Split('\n')[0]==p.Name+" v"+p.Version);
  var display=local??p.Notes.Split("<details>")[0].Trim();
  if(display=="")display="등록된 설명이 없습니다.";
  string Clean(string text)=>text.Replace("### ","").Replace("**","").Trim();
  content.Text=Clean(display);
  bool expanded=false;
  var history=Btn("이전 버전 이력",()=>{});
  history.Click+=async (_,_)=>{
   expanded=!expanded;history.Content=expanded?"현재 버전":"이전 버전 이력";
   scrollbox.ScrollToTop();
   if(!expanded){content.Text=Clean(display);return;}
   var summary=string.Join("\n\n────────────────────────\n\n",entries.Select(Clean));
   content.Text=summary;history.IsEnabled=false;
   try{
    var remote=await Online.History(p);
    if(remote.Length>0)content.Text=string.Join("\n\n────────────────────────\n\n",remote.Concat(entries).DistinctBy(s=>s.Split('\n')[0].Trim()).Select(Clean));
   }catch{content.Text=summary+"\n\n온라인 이력 조회 실패 · 내장 기록입니다.";}
   finally{history.IsEnabled=true;}
  };
  var go=Btn(p.Native?"설치":p.Name=="SJ-Controller Pro"?"Stream Deck 설치":"설치 안내",()=>{
   w.Close();
   if(p.Native)Install([p]);
   else if(p.Name=="SJ-Controller Pro")Deck(p);
   else Browse(p.Link);
  },true);
  go.IsEnabled=!p.Native||allow&&!Engine.Running&&engine.ObsVersion.StartsWith("33.");
  if(p.Name is TallyHub.Name or TallySetup.BridgeName){history.Visibility=Visibility.Collapsed;go.Visibility=Visibility.Collapsed;}
  var buttons=Pair(history,Line(Btn("GitHub 열기",()=>Browse(p.Link)),Btn("닫기",()=>w.Close()),go));
  DockPanel.SetDock(buttons,Dock.Bottom);panel.Children.Add(buttons);panel.Children.Add(scrollbox);
  w.Content=panel;w.ShowDialog();
 }
 void Deck(Package p){
  if(DeckAction(Engine.DeckVersion(),p.Version)=="상위 버전"){foot.Text="더 높은 버전이 설치되어 있습니다.";return;}
  if(!Confirm("SJ-Controller Pro v"+p.Version+"\nStream Deck 프로필을 백업한 뒤 설치하세요. 확인된 패키지를 다운로드해 Stream Deck 설치 창을 엽니다. 계속할까요?"))return;
  Work("Stream Deck 다운로드",async ()=>{
   var path=await Online.Verified(p,Meter(p.Name));
   try{
    var folder=Path.Combine(Preferences.Home,"StreamDeck",p.Version);Directory.CreateDirectory(folder);
    var dest=Path.Combine(folder,p.Asset);File.Copy(path,dest,true);
    Online.CheckDeck(dest,p);
    try{Browse(dest);foot.Text="Stream Deck에서 설치를 승인하세요.";}
    catch{OpenDirectory(folder);foot.Text="Stream Deck 앱을 설치한 뒤 패키지를 열어 주세요.";if(Confirm("Elgato Stream Deck 다운로드 페이지를 열까요?"))Browse("https://www.elgato.com/downloads");}
   }finally{File.Delete(path);}
  });
 }
 void SelfUpdate()=>Work("업데이트 확인 중…",async ()=>{
  var feed=await CheckManager();
  if(!feed.OnlineNow){foot.Text=feed.Status;return;}
  var release=feed.Update;
  if(release==null){foot.Text="현재 최신 버전입니다.";return;}
  if(Engine.Running)throw new Exception("OBS 종료 후 진행하세요.");
  if(!Confirm("SJ-Manager v"+release.Version+"을 설치하고 다시 실행할까요?")){foot.Text="업데이트 취소";return;}
  var path=await Online.Verified(release,Meter(release.Name));
  try{
   var next=Online.PrepareUpdate(release,path,AppContext.BaseDirectory);
   Process.Start(new ProcessStartInfo(next){UseShellExecute=false,ArgumentList={"--finish-update",Environment.ProcessId.ToString()}});
   busy=false;Close();
  }finally{File.Delete(path);}
 });
}
