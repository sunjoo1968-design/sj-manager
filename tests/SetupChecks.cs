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
  var feed=Online.ReadFeed(File.ReadAllBytes(args[5]));
  var hp=feed.Single(x=>x.Name==TallyHub.Name);
  var bp=feed.Single(x=>x.Name==TallySetup.BridgeName);
  string zip=args[2],small=args[3];
  void Assert(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
  void Reject(Action a){try{a();}catch(Exception ex)when(ex is IOException or InvalidDataException||ex.Message.Contains("SHA-256")){return;}throw new Exception("unexpected success");}
  try{
   Assert(e.Portable&&bridge.StartsWith(root)&&hp.Url!=bp.Url,"isolated portable OBS and split URLs");
   using(var file=System.IO.Compression.ZipFile.OpenRead(small))Assert(!file.Entries.Any(x=>x.FullName.StartsWith("hub/")),"no hub payload");
   using(var file=System.IO.Compression.ZipFile.OpenRead(zip))Assert(!file.Entries.Any(x=>x.FullName.StartsWith("plugins/")),"no bridge payload");
   Reject(()=>TallySetup.InstallHub(hub,small,hp));
   Assert(!Directory.Exists(hub),"bad hub hash");
   TallySetup.InstallHub(hub,zip,hp);
   Assert(!Directory.Exists(bridge)&&!TallySetup.Missing(hub)&&TallyHub.Installed(hub).ToString()==hp.Version&&File.ReadAllText(Path.Combine(parent,"keep.txt"))=="keep","hub alone with all firmware");
   var cfg=Path.Combine(hub,"wifi-tally.json");
   File.WriteAllText(cfg,"test configuration");
   var custom=Path.Combine(hub,"firmware",TallySetup.Firmware[0]);
   File.WriteAllText(custom,"custom firmware");
   var lost=Path.Combine(hub,"firmware",TallySetup.Firmware[1]);
   File.Delete(lost);
   var ver=TallyHub.Installed(hub);
   TallyHub.Update(hp,zip,hub,ver,true);
   Assert(File.ReadAllText(cfg)=="test configuration"&&File.ReadAllText(custom)=="custom firmware"&&!TallySetup.Missing(hub),"partial repair with custom firmware preserved");
   var tray=Path.Combine(hub,TallySetup.Tray);
   var prior=File.GetLastWriteTimeUtc(tray);
   var reference=Engine.Reference(bp,small);
   Assert(reference.Required.SequenceEqual(bp.Required)&&reference.Stamp==bp.Stamp,"bridge reference");
   e.Install(bp,small);
   Assert(TallySetup.InspectBridge(e,bp).Present&&e.Inspect(bp).Status==Health.Match,"bridge install and diagnostic");
   var window=new Manager(root);
   const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
   ((Preferences)typeof(Manager).GetField("pref",flags)!.GetValue(window)!).TallyRoot=hub;
   var list=(StackPanel)typeof(Manager).GetField("body",flags)!.GetValue(window)!;
   list.Children.Clear();
   typeof(Manager).GetMethod("DeckPanel",flags)!.Invoke(window,null);
   typeof(Manager).GetMethod("HubPanel",flags)!.Invoke(window,[null,new CheckBox()]);
   var groups=list.Children.Cast<Border>().Select(card=>((StackPanel)((DockPanel)card.Child).Children[0]).Children.OfType<Button>().ToArray()).ToArray();
   Assert(groups.Length==4&&groups.Skip(1).Take(2).All(g=>g.Select(b=>b.Content.ToString()).SequenceEqual(new[]{"재설치","다운로드","변경내역"})),"card actions");
   typeof(Manager).GetMethod("ShowPage",flags)!.Invoke(window,[0]);
   Assert(list.Children.Count>4,"plugin list with bridge");
   window.Close();
   Directory.Move(bridge,Path.Combine(root,"fresh"));
   Directory.Move(hub,Path.Combine(root,"detached"));
   var old=Path.Combine(args[4],"plugins","sj-tally");
   Directory.CreateDirectory(Path.Combine(bridge,"data"));
   foreach(var name in new[]{"sj-tally.dll","data/manifest.json"})File.Copy(Path.Combine(old,name),Path.Combine(bridge,name));
   var extra=Path.Combine(bridge,"data","custom.json");File.WriteAllText(extra,"user");
   Assert(e.Installed(bp)=="1.11.0","legacy bridge detection");
   Reject(()=>e.Install(bp with{Hash=new string('0',64)},small));
   e.Install(bp,small);
   Assert(!Directory.Exists(hub)&&e.Installed(bp)==bp.Version&&File.ReadAllText(extra)=="user","standalone bridge upgrade preserves user files");
   e.Restore(bp,e.History(bp).Single());
   Assert(e.Installed(bp)=="1.11.0"&&File.ReadAllText(extra)=="user","bridge rollback");
   Directory.Move(Path.Combine(root,"detached"),hub);
   Assert(File.GetLastWriteTimeUtc(tray)==prior,"hub untouched");
   Directory.CreateDirectory(Path.Combine(e.Plugins,"obs-tally-bridge"));
   Assert(TallySetup.InspectBridge(e,bp).Blocked,"legacy path blocked");
  }finally{Directory.Delete(root,true);}
 }
}
