using System.Reflection;
using System.Windows.Controls;
using System.IO;
namespace SJ;
static class SetupChecks {
 public static void Run(string[] args){
  var root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"sj-setup-"+Guid.NewGuid())).FullName;
  var bin=Directory.CreateDirectory(Path.Combine(root,"bin","64bit")).FullName;
  foreach(var n in new[]{"obs64.exe","obs.dll"})File.Copy(Path.Combine(args[1],"bin","64bit",n),Path.Combine(bin,n));
  File.WriteAllText(Path.Combine(root,"portable_mode.txt"),"");
  var e=new Engine(root);
  var parent=Directory.CreateDirectory(Path.Combine(root,"상위 폴더")).FullName;
  File.WriteAllText(Path.Combine(parent,"keep.txt"),"keep");
  var hub=TallySetup.UnderParent(parent);
  string bridge=TallySetup.Bridge(e);
  void Install(string path)=>TallySetup.Install(e,path,args[2],TallySetup.Full);
  void Assert(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
  try{
   if(!e.Portable||!bridge.StartsWith(root))throw new Exception("portable only");
   try{TallySetup.Install(e,hub,args[2],TallySetup.Full with{Hash="INVALID"});throw new Exception("invalid hash");}catch(InvalidDataException){}
   Assert(!Directory.Exists(hub)&&!Directory.Exists(bridge),"bad package leaves no install");
   Assert(TallySetup.InspectBridge(e,TallySetup.Full).Status=="미설치","missing bridge");
   Install(hub);
   Assert(TallySetup.HasBridge(e)&&TallyHub.Installed(hub)==Version.Parse(TallySetup.Full.Version)&&File.Exists(Path.Combine(bridge,"data","manifest.json")),"fresh OBS 33 bridge and hub");
   var info=TallySetup.InspectBridge(e,TallySetup.Full);
   Assert(info.Present&&info.Version==Version.Parse(TallySetup.Full.Version)&&File.Exists(info.Path),"bridge status and path");
   Assert(TallySetup.UnderParent(parent)==hub&&hub==Path.Combine(parent,"SJ-Tally","hub")&&File.ReadAllText(Path.Combine(parent,"keep.txt"))=="keep","auto folder and reuse");
   Assert(TallySetup.InspectBridge(e,TallySetup.Full with{Dll=new string('0',64)}).Blocked,"wrong DLL hash");
   var window=new Manager(root);
   const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
   ((Preferences)typeof(Manager).GetField("pref",flags)!.GetValue(window)!).TallyRoot=hub;
   var list=(StackPanel)typeof(Manager).GetField("body",flags)!.GetValue(window)!;
   if(args.Length>6){
    var feed=(Dictionary<string,Package>)typeof(Manager).GetField("online",flags)!.GetValue(window)!;
    foreach(var item in Online.ReadFeed(File.ReadAllBytes(args[6])))feed[item.Name]=item;
   }
   list.Children.Clear();
   typeof(Manager).GetMethod("DeckPanel",flags)!.Invoke(window,null);
   typeof(Manager).GetMethod("HubPanel",flags)!.Invoke(window,[null]);
   var cards=list.Children.Cast<Border>().ToArray();
   var groups=cards.Select(card=>((StackPanel)((DockPanel)card.Child).Children[0]).Children.Cast<Button>().ToArray()).ToArray();
   Assert(cards.Length==4&&cards.All(c=>c.Background.ToString()==cards[0].Background.ToString()&&c.Padding==cards[0].Padding),"Stream Deck card style");
   Assert(groups.Skip(1).Take(2).All(g=>g.Select(b=>b.Content.ToString()).SequenceEqual(new[]{"재설치","다운로드","변경내역"}))&&groups[3].Select(b=>b.Content.ToString()).SequenceEqual(new[]{"폴더 변경","폴더 열기"}),"Tally card actions");
   foreach(int width in new[]{650,860}){
    list.Measure(new System.Windows.Size(width,double.PositiveInfinity));
    list.Arrange(new System.Windows.Rect(0,0,width,list.DesiredSize.Height));
    var reference=groups[0][2];
    double Left(Button b)=>b.TranslatePoint(new System.Windows.Point(),list).X;
    foreach(var group in groups.Skip(1))
     for(int i=1;i<=group.Length;i++)
      Assert(group[^i].RenderSize==reference.RenderSize&&reference.ActualWidth>0&&Math.Abs(Left(group[^i])-Left(groups[0][^i]))<0.1,"button size and alignment "+width);
   }
   if(args.Length>5){
    ((TextBlock)((DockPanel)cards[3].Child).Children[1]).Text="Hub 경로   ·   "+(args.Length>7?args[7]:hub);
    list.UpdateLayout();
    var bmp=new System.Windows.Media.Imaging.RenderTargetBitmap(1075,(int)Math.Ceiling(list.ActualHeight*1.25),120,120,System.Windows.Media.PixelFormats.Pbgra32);
    bmp.Render(list);
    var png=new System.Windows.Media.Imaging.PngBitmapEncoder();png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
    using var output=File.Create(args[5]);png.Save(output);
   }
   window.Close();
   var saved=new Dictionary<string,string>();
   foreach(var file in new[]{"wifi-tally.json","vtally-web-options.json","custom.ini","firmware/user.bin"}){
    var path=Path.Combine(hub,file);Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    File.WriteAllText(path,Guid.NewGuid().ToString());saved[path]=Engine.Sha(path);
   }
   var config=Path.Combine(bridge,"custom.json");
   File.WriteAllText(config,"test");
   var pkg=TallySetup.Full;
   var tray=Path.Combine(hub,TallySetup.Tray);
   var dll=Path.Combine(bridge,"sj-tally.dll");
   var manifest=Path.Combine(bridge,"data","manifest.json");
   var current=Version.Parse(pkg.Version);
   var stamp=File.GetLastWriteTimeUtc(dll);
   var copy=TallyHub.Update(pkg,args[2],hub,current,true);
   Assert(File.Exists(Path.Combine(copy,TallySetup.Tray))&&stamp==File.GetLastWriteTimeUtc(dll)&&saved.All(x=>Engine.Sha(x.Key)==x.Value),"hub reinstall and settings");
   var time=File.GetLastWriteTimeUtc(tray);
   var bak=TallySetup.Upgrade(e,"",pkg,args[2],null,current,true).Trim();
   Assert(File.Exists(Path.Combine(bak,"sj-tally.dll"))&&Engine.Sha(dll)==pkg.Dll&&time==File.GetLastWriteTimeUtc(tray)&&File.ReadAllText(config)=="test","bridge reinstall independent of hub");
   Directory.Move(bridge,Path.Combine(root,"first"));
   TallySetup.Install(e,"",args[2],pkg,true);
   Assert(TallySetup.InspectBridge(e,pkg).Present&&time==File.GetLastWriteTimeUtc(tray),"standalone bridge install");
   File.Copy(Path.Combine(root,"first","custom.json"),config);
   var oldBridge=Path.Combine(args[4],"plugins","sj-tally");
   foreach(var n in new[]{"sj-tally.dll","data/manifest.json"})File.Copy(Path.Combine(oldBridge,n),Path.Combine(bridge,n),true);
   foreach(var n in new[]{TallySetup.Tray,"vtally-server-obs.exe"})File.Copy(Path.Combine(args[3],n),Path.Combine(hub,n),true);
   var prev=TallyHub.Installed(hub);
   var bv=TallySetup.BridgeVersion(bridge);
   var prior=new[]{dll,manifest,tray,Path.Combine(hub,"vtally-server-obs.exe"),config}.ToDictionary(x=>x,Engine.Sha);
   void Upgrade(Package p)=>TallySetup.Upgrade(e,hub,p,args[2],prev,bv);
   void Reject(Package p){
    try{Upgrade(p);throw new Exception("accepted");}catch(Exception err)when(err is IOException or InvalidDataException){}
    Assert(prior.All(x=>Engine.Sha(x.Key)==x.Value),"rollback both components");
   }
   Reject(pkg with{Dll=new string('0',64)});
   foreach(var path in new[]{manifest,tray}){
    using var handle=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read);
    Reject(pkg);
   }
   Upgrade(pkg);
   Assert(TallyHub.Installed(hub).ToString()==pkg.Version&&Engine.Sha(dll)==pkg.Dll&&saved.All(x=>Engine.Sha(x.Key)==x.Value),"combined upgrade + all settings");
   foreach(var n in new[]{"sj-tally.dll","data/manifest.json"})File.Copy(Path.Combine(oldBridge,n),Path.Combine(bridge,n),true);
   var trayTime=File.GetLastWriteTimeUtc(tray);
   TallySetup.Upgrade(e,hub,pkg,args[2],TallyHub.Installed(hub),bv);
   Assert(File.GetLastWriteTimeUtc(tray)==trayTime&&Engine.Sha(dll)==pkg.Dll,"bridge only");
   Install(hub);Install(Path.Combine(root,"second"));
   Assert(File.ReadAllText(config)=="test","existing bridge preserved");
   Directory.Move(bridge,Path.Combine(root,"original"));
   var old=Path.Combine(hub,TallySetup.Tray);
   File.Copy(Path.Combine(args[3],TallySetup.Tray),old,true);
   var hash=Engine.Sha(old);
   Install(hub);
   Assert(TallySetup.HasBridge(e)&&Engine.Sha(old)==hash&&saved.All(x=>Engine.Sha(x.Key)==x.Value),"bridge only, older hub and all settings unchanged");
   var other=Directory.CreateDirectory(Path.Combine(root,"partial")).FullName;
   File.WriteAllText(Path.Combine(other,"wifi-tally.json"),"saved");
   try{Install(other);throw new Exception("incomplete");}catch(IOException){}
   Assert(Directory.GetFiles(other).Length==1,"incomplete folder protected");
   Directory.CreateDirectory(Path.Combine(e.Plugins,"obs-tally-bridge"));
   try{Install(hub);throw new Exception("duplicate");}catch(IOException){}
   Assert(true,"legacy bridge blocked");
  }finally{Directory.Delete(root,true);}
 }
}
