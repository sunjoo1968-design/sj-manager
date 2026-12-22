using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace SJ;
public partial class Manager:Window {
 const string Blue="#235DE1",Gray="#929EB5",White="#F2F5FB",Green="#5BE2AA",Gold="#FFCA68",Pane="#232833";
 static SolidColorBrush ColorOf(string hex)=>(SolidColorBrush)new BrushConverter().ConvertFromString(hex)!;
 static TextBlock Text(string s,double size=14,string color=White,bool bold=false)=>new(){Text=s,FontSize=size,Foreground=ColorOf(color),FontWeight=bold?FontWeights.SemiBold:FontWeights.Normal,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap};
 static Border Box(UIElement element,string fill=Pane,int pad=16)=>new(){Child=element,Background=ColorOf(fill),Padding=new Thickness(pad),CornerRadius=new CornerRadius(8),Margin=new Thickness(0,0,0,10)};
 static StackPanel Line(params UIElement[] controls){
  var s=new StackPanel{Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
  foreach(var c in controls){if(c is FrameworkElement f)f.Margin=new Thickness(0,0,10,0);s.Children.Add(c);}return s;
 }
 static DockPanel Pair(UIElement left,UIElement right){
  var d=new DockPanel();DockPanel.SetDock(right,Dock.Right);d.Children.Add(right);d.Children.Add(left);return d;
 }
 static CheckBox Check(string label,bool value,Action<bool> change){
  var c=new CheckBox{Content=label,Foreground=ColorOf(White),IsChecked=value,VerticalContentAlignment=VerticalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,Padding=new Thickness(6,0,0,0)};
  c.Click+=(_,_)=>change(c.IsChecked==true);return c;
 }
 Button Btn(string s,Action click,bool primary=false){
  var b=new Button{Content=s,Foreground=ColorOf(White),Background=ColorOf(primary?Blue:"#353D4D"),Padding=new Thickness(14,8,14,8),FontWeight=FontWeights.SemiBold,Cursor=System.Windows.Input.Cursors.Hand};
  b.Click+=(_,_)=>{try{click();}catch(Exception ex){Error(ex);}};return b;
 }
 readonly string[] titles={"플러그인 관리","시스템 진단","백업 및 복구","업데이트 설정"};
 readonly string[] icons={"\uE74C","\uE9D9","\uE8B7","\uE713"};
 readonly StackPanel nav=new(),body=new();
 readonly ScrollViewer scroll=new(){VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
 readonly TextBlock heading=Text("",28,White,true),foot=Text("준비",13,Gray),state=Text("",14,Green,true);
 readonly DockPanel actions=new();
 readonly Package[] stable=Package.Catalog();
 readonly Dictionary<string,Package> online=new();
 readonly HashSet<string> selection=new();
 readonly Dictionary<string,string> installed=new();
 readonly Preferences pref;
 Engine engine;
 int page;
 bool busy;
 string last="내장 배포 목록";
 Package Target(Package p)=>!pref.Latest&&p.Native?Approved(p):online.GetValueOrDefault(p.Name,p);
 public Manager(string? path){
  pref=Preferences.Load();if(path!=null)pref.Root=path;
  engine=new Engine(pref.Root);
  Title="SJ-Manager   •   SunjooAn   v0.2.14";Width=1140;Height=790;MinWidth=960;MinHeight=640;
  WindowStartupLocation=WindowStartupLocation.CenterScreen;FontFamily=new FontFamily("Malgun Gothic");FontSize=14;Background=ColorOf("#191D26");
  Resources.Add(typeof(Button),XamlReader.Parse("""
   <Style xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" TargetType="Button">
    <Setter Property="Template"><Setter.Value><ControlTemplate TargetType="Button">
     <Border Background="{TemplateBinding Background}" Padding="{TemplateBinding Padding}" CornerRadius="6">
      <ContentPresenter HorizontalAlignment="{TemplateBinding HorizontalContentAlignment}" VerticalAlignment="Center"/>
     </Border>
     <ControlTemplate.Triggers>
      <Trigger Property="IsMouseOver" Value="True"><Setter Property="Opacity" Value="0.8"/></Trigger>
      <Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value="0.4"/></Trigger>
     </ControlTemplate.Triggers>
    </ControlTemplate></Setter.Value></Setter>
   </Style>
  """));
  var root=new DockPanel{Background=Background};Content=root;
  var rail=new DockPanel{Width=201,Background=ColorOf("#11151E")};DockPanel.SetDock(rail,Dock.Left);root.Children.Add(rail);
  var logo=Line(Text("☷",26,"#508AFF",true),Text("SJ-Manager",20,White,true));logo.Margin=new Thickness(17,22,0,34);DockPanel.SetDock(logo,Dock.Top);rail.Children.Add(logo);
  var credit=Text("SunjooAn   ·   v0.2.14",13,Gray);credit.Margin=new Thickness(22);DockPanel.SetDock(credit,Dock.Bottom);rail.Children.Add(credit);
  managerStatus=Btn("매니저 확인 중…",SelfUpdate);
  managerStatus.FontSize=12;managerStatus.Margin=new Thickness(9,0,9,0);
  DockPanel.SetDock(managerStatus,Dock.Bottom);rail.Children.Add(managerStatus);
  rail.Children.Add(nav);
  var content=new DockPanel{Margin=new Thickness(24,18,24,12)};root.Children.Add(content);
  var head=Pair(heading,state);head.Margin=new Thickness(0,0,0,18);DockPanel.SetDock(head,Dock.Top);content.Children.Add(head);
  DockPanel.SetDock(progress,Dock.Bottom);content.Children.Add(progress);foot.Margin=new Thickness(0,10,0,0);DockPanel.SetDock(foot,Dock.Bottom);content.Children.Add(foot);
  DockPanel.SetDock(actions,Dock.Bottom);content.Children.Add(actions);scroll.Content=body;content.Children.Add(scroll);
  var timer=new System.Windows.Threading.DispatcherTimer{Interval=TimeSpan.FromSeconds(2)};
  var deckVersion=Engine.DeckVersion();
  bool running=Engine.Running;
  var hubRunning=TallyHub.Running;
  timer.Tick+=(_,_)=>{if(busy)return;
   var current=Engine.DeckVersion();
   var currentHub=TallyHub.Running;
   if(current!=deckVersion||running!=Engine.Running||currentHub!=hubRunning){
    hubRunning=currentHub;
    running=Engine.Running;ShowPage(page);
    if(current!=deckVersion)foot.Text="Stream Deck · SJ-Controller Pro  "+current;
    deckVersion=current;
   }};
  Closed+=(_,_)=>timer.Stop();
  Loaded+=(_,_)=>{ShowPage(0);timer.Start();if(pref.Auto)RefreshOnline();else _ = CheckManager();};
  Closing+=(_,e)=>{if(busy){e.Cancel=true;foot.Text="진행 중인 작업이 끝나면 닫을 수 있습니다.";}};
 }
 void Error(Exception e){MessageBox.Show(this,e is UnauthorizedAccessException?"쓰기 권한이 없습니다. OBS를 닫고 공식 SJ-Manager를 관리자 권한으로 다시 실행하세요.\n"+e.Message:e.Message,"SJ-Manager",MessageBoxButton.OK,MessageBoxImage.Warning);}
 bool Confirm(string text)=>MessageBox.Show(this,text,"SJ-Manager",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
 async void Work(string message,Func<Task> task){
  if(busy)return;
  busy=true;actions.IsEnabled=body.IsEnabled=nav.IsEnabled=false;foot.Text=message;
  try{await task();}
  catch(Exception e){foot.Text="작업 중단 · "+e.Message;Error(e);}
  finally{progress.Visibility=Visibility.Collapsed;busy=false;actions.IsEnabled=body.IsEnabled=nav.IsEnabled=true;var outcome=foot.Text;ShowPage(page);foot.Text=outcome;}
 }
 void RefreshOnline()=>Work("통합 업데이트 목록 확인 중…",async ()=>{
  var feed=await CheckManager();
  online.Clear();
  foreach(var p in feed.Products.Where(x=>x.Name!="SJ-Manager"))online[p.Name]=p;
  foot.Text=last=feed.Status;
 });
 void Add(UIElement c)=>body.Children.Add(c);
 void Buttons(UIElement left,params UIElement[] right){actions.Children.Add(Pair(left,Line(right)));}
 void ShowPage(int n){
  if(n!=page)scroll.ScrollToTop();
  page=n;heading.Text=titles[n];nav.Children.Clear();body.Children.Clear();actions.Children.Clear();
  for(int j=0;j<4;j++){
   int i=j;var b=Btn("",()=>ShowPage(i),i==page);
   var icon=Text(icons[i],18);icon.FontFamily=new FontFamily("Segoe MDL2 Assets");
   b.Content=Line(icon,Text(titles[i],15,White,true));b.Margin=new Thickness(9,2,9,2);b.Padding=new Thickness(14,14,0,14);
   b.HorizontalContentAlignment=HorizontalAlignment.Left;if(i!=page)b.Background=Brushes.Transparent;nav.Children.Add(b);
  }
  try{
   state.Text=!engine.ObsVersion.StartsWith("33.")?"OBS 33 경로 확인":$"OBS {engine.ObsVersion}   ·   "+(Engine.Running?"실행 중  /  설치 잠김":"종료됨");
   state.Foreground=ColorOf(Engine.Running||!engine.ObsVersion.StartsWith("33.")?Gold:Green);
   if(n==0)ListPage();else if(n==1)Diagnostics();else if(n==2)Backups();else Settings();
  }catch(Exception ex){Add(Box(Text(ex.Message,14,Gold)));if(n!=3)Add(Btn("설치 경로 설정",()=>ShowPage(3)));}
 }
 static Grid Row(params UIElement[] cells){
  var grid=new Grid{Margin=new Thickness(10,5,10,5)};
  double[] sizes={32,2.2,1,1,1.4,245};
  for(int i=0;i<cells.Length;i++){
   grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(sizes[i],i is 0 or 5?GridUnitType.Pixel:GridUnitType.Star)});
   Grid.SetColumn(cells[i],i);grid.Children.Add(cells[i]);
  }return grid;
 }
 static void Browse(string url)=>Process.Start(new ProcessStartInfo(url){UseShellExecute=true});
 readonly Button managerStatus;
 async Task<Online.Result> CheckManager(){
  managerStatus.IsEnabled=false;
  try{
   var feed=await Online.CatalogUpdate();
   var next=feed.Update;
   managerStatus.Content=!feed.OnlineNow?"매니저 · 확인 실패":next!=null?"업데이트 v"+next.Version:"매니저 최신 버전";
   managerStatus.Background=ColorOf(next==null?Pane:Blue);
   managerStatus.ToolTip=feed.Status;
   return feed;
  }finally{managerStatus.IsEnabled=true;}
 }
 void SavePackage(Package p){
  var dialog=new SaveFileDialog{FileName=p.Asset,Filter="배포 파일|*"+Path.GetExtension(p.Asset)};
  if(dialog.ShowDialog(this)!=true)return;
  var dest=dialog.FileName;
  Work(p.Name+" 다운로드 중…",async ()=>{
   var tmp=await Fetch(p);
   var part=dest+"."+Guid.NewGuid().ToString("N")+".part";
   try{
    await Task.Run(()=>{
     File.Copy(tmp,part);
     if(Engine.Sha(part)!=p.Hash)throw new Exception("파일 검증 실패");
     File.Move(part,dest,true);
    });
    foot.Text="저장 완료 · "+dest;
   }finally{File.Delete(tmp);File.Delete(part);}
  });
 }
 Button QuickButton(StackPanel panel,string title,Action run,bool primary=false){
   var b=Btn(title,run,primary);b.FontSize=12;b.MinWidth=70;b.Padding=new Thickness(7,6,7,6);
   b.Margin=new Thickness(0,0,6,0);panel.Children.Add(b);return b;
  }
 StackPanel QuickActions(Package p,string cur,bool allow,Diagnosis? d,bool diagnostics=false){
  var panel=Line();
  Button ActionButton(string title,Action run,bool primary=false)=>QuickButton(panel,title,run,primary);
  if(!p.Native){
   if(p.Name=="SJ-Controller Pro"){
    var label=DeckAction(cur,p.Version);
    ActionButton(label,()=>Deck(p),cur!=p.Version).IsEnabled=p.Hash.Length==64&&label!="상위 버전";
   }
   else ActionButton("설치 안내",()=>Browse(p.Link));
  }else if(allow){
   var b=ActionButton(cur=="—"?"설치":Version.Parse(cur)>Version.Parse(p.Version)?"안정판 복귀":"업데이트",()=>Install([p]),true);
   b.IsEnabled=!Engine.Running&&engine.ObsVersion.StartsWith("33.");
   if(!b.IsEnabled){b.ToolTip="OBS 33 경로 확인 및 OBS 종료 후 설치하세요.";ToolTipService.SetShowOnDisabled(b,true);}
  }else if(d!=null&&d.Status is Health.Match or Health.Timestamp or Health.Broken or Health.Different){
   bool fix=d.Status is Health.Broken or Health.Different;
   ActionButton(fix?"복구":"재설치",()=>Repair(p,d),fix).IsEnabled=CanRepair(p,d);
  }else if(d!=null&&!diagnostics)ActionButton("진단",()=>ShowPage(1));
  ActionButton("다운로드",()=>SavePackage(p)).IsEnabled=p.Hash.Length==64;
  ActionButton("변경내역",()=>Notes(p,cur,allow));
  if(diagnostics&&d!=null)ActionButton("상세",()=>Details(p,d));
  return panel;
 }
 internal static string DeckAction(string current,string target)=>
  !Version.TryParse(current,out var v)?"설치":v==Version.Parse(target)?"재설치":v<Version.Parse(target)?"업데이트":"상위 버전";
 void DeckPanel(){
  var p=Target(stable.Single(x=>x.Name=="SJ-Controller Pro"));
  var cur=Engine.DeckVersion();
  var status=cur=="—"?"미설치":cur=="미확인"?"확인 필요":"설치 "+cur;
  ProductCard("Stream Deck   ·   "+p.Name,status,p.Version,cur==p.Version,QuickActions(p,cur,false,null));
 }
 void ProductCard(string name,string status,string version,bool current,StackPanel controls,string? hint=null,string? detail=null,CheckBox? select=null){
  var title=new StackPanel();
  title.Children.Add(Text(name,15,White,true));
  title.Children.Add(Text(status+"     /     배포 "+version,13,current?Green:Gold));
  if(detail!=null)title.Children.Add(Text(detail,12,current?Gray:Gold));
  if(select!=null)controls.Children.Insert(0,select);
  var card=Box(Pair(title,controls),"#23334B",12);
  card.ToolTip=hint;Add(card);
 }
 void ListPage(){
  installed.Clear();
  foreach(var p in stable)installed[p.Name]=engine.Installed(p);
  var candidates=new List<Package>();var updates=new List<Package>();int present=0;
  CheckBox? bridgeCheck=null;
  var list=new StackPanel();
  list.Children.Add(Row(Text(""),Text("프로그램",13,Gray),Text("설치 버전",13,Gray),Text("배포 버전",13,Gray),Text("상태",13,Gray),Text("작업",13,Gray)));
  foreach(var orig in stable.Where(x=>x.Name!="SJ-Controller Pro"&&x.Name!=TallyHub.Name).OrderByDescending(p=>p.Native)){
   var p=Target(orig);var cur=installed[p.Name];var held=pref.Hold.Contains(p.Name);
   bool has=Version.TryParse(cur,out var ver),missing=cur=="—",newer=has&&ver<Version.Parse(p.Version);
   if(has&&p.Native)present++;
   bool blocked=p.Name==TallySetup.BridgeName?TallySetup.InspectBridge(engine,p).Blocked:p.Native&&engine.Conflicts(p).Length>0;
   string status=!p.Native?"외부 설치":blocked?"중복 경로":held?"버전 고정":missing?"미설치":!has?"검사 필요":newer?"업데이트":cur==p.Version?"설치됨":"상위 버전";
   bool pinnedRollback=p.Native&&!pref.Latest&&File.Exists(Metadata(p))&&has&&ver>Version.Parse(p.Version);
   if(pinnedRollback&&!blocked&&!held)status="안정판 복귀";
   bool allow=p.Native&&!held&&!blocked&&(missing||newer||pinnedRollback)&&p.Hash.Length==64;
   if(allow){candidates.Add(p);if(newer)updates.Add(p);}else selection.Remove(p.Name);
   var check=Check("",selection.Contains(p.Name),yes=>{if(yes)selection.Add(p.Name);else selection.Remove(p.Name);UpdateCount();});
   check.IsEnabled=allow;
   if(p.Name==TallySetup.BridgeName){bridgeCheck=check;continue;}
   var baseline=Baseline(p);
   var d=p.Native?engine.Inspect(baseline):null;
   if(!allow&&!held&&!blocked&&d?.Status is (Health.Broken or Health.Different))status="검사 필요";
   var controls=QuickActions(baseline,cur,allow,d);
   list.Children.Add(Row(check,Text(p.Name,14,White,true),Text(cur,13,Gray),Text(p.Version),Text(status,13,status=="설치됨"?Green:status=="외부 설치"?Gray:Gold,true),controls));
  }
  var register=Btn(engine.MenuOld?"도구 메뉴 갱신":engine.Registered?"도구 메뉴 등록됨":"OBS 도구 메뉴 등록",Register);
  register.IsEnabled=(!engine.Registered||engine.MenuOld)&&!Engine.Running&&engine.ObsVersion.StartsWith("33.");
  Add(Box(Pair(Text((engine.Portable?"포터블":"기본 설치")+"   ·   "+engine.Plugins,14,White,true),Line(Btn("폴더 열기",()=>OpenDirectory(engine.Plugins)),register)),Pane,10));
  var stats=new UniformGrid{Columns=4};
  foreach(var entry in new[]{("설치 확인",present,Green),("업데이트",updates.Count,Gold),("미설치",stable.Count(x=>x.Native&&installed[x.Name]=="—"),"#94BEFF"),("외부 설치",2,Gray)}){
   var tile=Box(Pair(Text(entry.Item1,13,Gray),Text(entry.Item2.ToString(),22,entry.Item3,true)),Pane,12);tile.Margin=new Thickness(0,0,7,10);stats.Children.Add(tile);
  }
  Add(stats);DeckPanel();HubPanel(null,bridgeCheck);
  if(results.Count>0)Add(Box(Pair(Text(string.Join("\n",results),13),Btn("닫기",()=>{results.Clear();ShowPage(0);})),Pane,10));
  Add(Box(list,Pane,5));
  void Select(IEnumerable<Package> items){selection.Clear();foreach(var p in items)selection.Add(p.Name);ShowPage(0);}
  installButton=Btn("",()=>Install(candidates.Where(p=>selection.Contains(p.Name)).ToArray()),true);
  UpdateCount();
  Buttons(Line(Btn("미설치 선택",()=>Select(candidates.Where(p=>installed[p.Name]=="—"))),Btn("업데이트만",()=>Select(updates)),Btn("해제",()=>Select([]))),Btn("버전 확인",RefreshOnline),installButton);
  foot.Text=last;
 }
 Button? installButton;
 void UpdateCount(){
  if(installButton==null)return;
  installButton.Content=$"선택 설치 / 업데이트 ({selection.Count})";
  installButton.IsEnabled=selection.Count>0&&engine.ObsVersion.StartsWith("33.")&&!Engine.Running;
 }
 void Register(){
  if(!Confirm("OBS 도구 메뉴에 SJ-Manager를 등록 또는 갱신할까요?\n"+engine.Menu+"\nOBS를 직접 시작한 뒤 도구 메뉴에서 열 수 있습니다."))return;
  Work("메뉴 등록 중…",async ()=>{await Task.Run(()=>engine.Register(engine.MenuOld));foot.Text="등록 완료 · OBS → 도구 → SJ-Manager";});
 }
 void ChooseFolder(){
  var dlg=new OpenFolderDialog{Title="OBS 설치 폴더 선택 · bin 폴더의 상위 경로"};
  if(dlg.ShowDialog()!=true)return;
  var next=new Engine(dlg.FolderName);
  if(!next.ObsVersion.StartsWith("33."))throw new Exception("OBS 33 실행 파일을 찾지 못했습니다.");
  engine=next;pref.Root=next.Root;pref.Save();selection.Clear();ShowPage(page);
 }
 void Install(Package[] items){
  if(items.Length==0||!Confirm("OBS 종료 상태에서 선택한 모듈만 설치합니다.\n기존 모듈은 개별 백업합니다.\n\n"+string.Join("\n",items.Select(p=>p.Name+"  "+installed[p.Name]+" → "+p.Version))+"\n\n"+engine.Plugins))return;
  Work("설치 준비 중",async ()=>{
   int done=0;results.Clear();
   foreach(var p in items){
    foot.Text=$"{done+1}/{items.Length}   {p.Name} 다운로드 및 검증 중…";
    try{
     string path=await Fetch(p);
     try{await Task.Run(()=>{if(engine.Installed(p)!=installed[p.Name])throw new Exception("설치 상태가 변경되었습니다.");engine.Install(p,path);});}
     finally{File.Delete(path);}
    }catch(Exception e){results.Add(p.Name+" · 실패 · "+e.Message);continue;}
    results.Add(p.Name+" v"+p.Version+" · 설치 완료");
    selection.Remove(p.Name);done++;
   }
   foot.Text=$"설치 완료 {done}개 · 실패 {items.Length-done}개 · 제품별 결과를 확인하세요.";
  });
 }
 void Diagnostics(){
  var report=new List<string>();
  void Test(string name,bool pass,string info){
   report.Add($"{name}   {(pass?"정상":"확인")}   {info}");
   Add(Box(Pair(Text(name+"     "+info,14),Text(pass?"✓  정상":"!  확인 필요",14,pass?Green:Gold,true)),Pane,12));
  }
  Test("OBS 33",engine.ObsVersion.StartsWith("33."),engine.ObsVersion);
  var disk=new DriveInfo(Path.GetPathRoot(engine.Base)!);
  Test("설치 디스크",disk.AvailableFreeSpace>1073741824,$"여유 공간 {disk.AvailableFreeSpace/1073741824d:F1} GB");
  Test("OBS 도구 메뉴",File.Exists(Path.Combine(engine.Plugins,"sj-manager","sj-manager.dll")),"SJ-Manager");
  DeckPanel();
  HubPanel(report);
  foreach(var original in stable.Where(p=>p.Native&&p.Name!=TallySetup.BridgeName))DiagnosticRow(Baseline(Target(original)),report);
  Add(Box(Text("SJ-Multiview의 프로그램·프리뷰 표시는 OBS 내부에서 동작합니다. 외부 탈리 브리지는 필수 설치 항목이 아닙니다.",13,Gray)));
  Buttons(Text("검사는 읽기 전용 · 복구 전 백업",13,Gray),Btn("보고서 저장",()=>{
   var d=new SaveFileDialog{FileName="SJ-Diagnostics.txt",Filter="텍스트|*.txt"};
   if(d.ShowDialog()==true)File.WriteAllLines(d.FileName,report);
  }),Btn("다시 검사",()=>ShowPage(1),true));
 }
 void Backups(){
  Add(Box(Pair(Text("OBS 설정 백업   ·   현재 Windows 사용자 전용",13,Gray),Btn("보관함",()=>OpenDirectory(engine.Archive))),Pane,8));
  ConfigPanel("scenes","장면 모음");ConfigPanel("profiles","프로필");
  Add(Box(Text("플러그인 파일 백업   ·   "+engine.Backups,13,Gray)));
  foreach(var p in stable.Where(p=>p.Native)){
   var history=engine.History(p).OrderByDescending(s=>s.Time).ToArray();
   var now=Btn("지금 백업",()=>Work("백업 중…",async ()=>{await Task.Run(()=>engine.Backup(p));foot.Text=p.Name+" 백업 완료";}));
   now.IsEnabled=File.Exists(engine.Binary(p))&&!Engine.Running;
   var choices=history.Select(s=>new BackupChoice($"{s.Time:yyyy-MM-dd  HH:mm:ss}    v{s.Version}",
    File.Exists(Path.Combine(s.Dir,"files",p.Module+".dll")),()=>{
     if(Confirm($"{p.Name} v{s.Version}   ·   {s.Time:yyyy-MM-dd HH:mm:ss} 시점으로 복구할까요?\n현재 파일도 먼저 백업합니다."))
      Work("복구 중…",async ()=>{await Task.Run(()=>engine.Restore(p,s));foot.Text=p.Name+" 복구 완료";});
    })).ToArray();
   BackupRow(p.Name+"   ·   "+engine.Installed(p),choices,now);
  }
  Buttons(Text("복구 전 자동 백업 · 이전 기록은 날짜에서 선택하세요.",13,Gray),Btn("백업 위치 열기",()=>{if(Directory.Exists(engine.Backups))Browse(engine.Backups);else foot.Text="백업이 없습니다.";}));
 }
 void Settings(){
  Add(Box(Pair(Text("플러그인 설치 폴더    "+engine.Plugins+"\nOBS 실행 경로    "+engine.Root),Btn("OBS 위치 변경",ChooseFolder))));
  Add(Box(Check("SJ-Manager를 열 때 통합 목록으로 플러그인 버전 확인",pref.Auto,v=>pref.Auto=v)));
  Add(Box(Check("최신 정식판 사용  ·  해제 시 지정한 방송 안정판 사용 (미지정 제품은 내장 기준 버전)",pref.Latest,v=>pref.Latest=v)));
  Add(Box(Text("설치는 직접 승인할 때만 진행됩니다. OBS 실행 중에는 플러그인 설치와 복구가 잠깁니다.",14,"#9EEBDE"),"#123638"));
  Add(Text("업데이트 제외 및 버전 고정",17,White,true));
  var grid=new UniformGrid{Columns=2,Margin=new Thickness(0,16,0,0)};
  foreach(var p in stable.Where(p=>p.Native)){
   var c=Check(p.Name,pref.Hold.Contains(p.Name),v=>{if(v)pref.Hold.Add(p.Name);else pref.Hold.Remove(p.Name);});
   c.Margin=new Thickness(0,0,0,20);grid.Children.Add(c);
  }
  Add(Box(grid));Add(Box(Pair(Text("방송 안정판은 이 PC에 검증한 파일을 보관합니다.",13,Gray),Btn("방송 안정판 지정",ManageStable))));
  Add(Box(Pair(Text("SJ-Manager   v0.2.14",14,White,true),Btn("자체 업데이트 확인",SelfUpdate))));
  Buttons(Text(last,13,Gray),Btn("설정 저장",()=>{pref.Save();foot.Text="설정 저장 완료";ShowPage(0);if(pref.Latest)RefreshOnline();},true));
 }
 [STAThread] public static int Main(string[] args){
  try{
   if(args.Length==2&&args[0]=="--finish-update"){Online.FinishUpdate(int.Parse(args[1]));return 0;}
   using var mutex=new Mutex(true,@"Local\SunjooAn.SJ-Manager",out bool first);
   if(!first){
    foreach(var p in Process.GetProcessesByName("SJ-Manager"))if(p.MainWindowHandle!=0){ShowWindow(p.MainWindowHandle,9);SetForegroundWindow(p.MainWindowHandle);break;}
    return 0;
   }
   var app=new Application();
   var window=new Manager(args.Length==2&&args[0]=="--obs"?args[1]:null);
   return app.Run(window);
  }catch(Exception e){MessageBox.Show(e.Message,"SJ-Manager");return 1;}
 }
 [System.Runtime.InteropServices.DllImport("user32.dll")]static extern bool SetForegroundWindow(IntPtr hwnd);
 [System.Runtime.InteropServices.DllImport("user32.dll")]static extern bool ShowWindow(IntPtr hwnd,int cmd);
}
