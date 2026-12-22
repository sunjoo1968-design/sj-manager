using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace SJ;
static class Checks {
 static void Assert(bool ok,string text){if(!ok)throw new Exception(text);Console.WriteLine("PASS "+text);}
 [STAThread] public static void Main(string[] args){
  if(args.FirstOrDefault()=="--fresh"){
   using var first=Online.FreshRequest();
   using var second=Online.FreshRequest();
   Assert(first.RequestUri!=second.RequestUri && first.Headers.CacheControl is {NoCache:true,NoStore:true} && first.Headers.CacheControl.MaxAge==TimeSpan.Zero,"unique URL and cache bypass");
   for(int i=0;i<2;i++){
    var result=Online.CatalogUpdate().GetAwaiter().GetResult();
    Assert(result.OnlineNow && result.Products.Length==13,result.Status);
   }
   return;
  }
  if(args.FirstOrDefault()=="--fetch-tally"){
   var tmp=Online.Verified(TallySetup.Full,null).GetAwaiter().GetResult();
   try{File.Copy(tmp,args[1]);}finally{File.Delete(tmp);}
   Console.WriteLine("PASS anonymous download and SHA-256");return;
  }
  if(args.FirstOrDefault()=="--setup"){SetupChecks.Run(args);return;}
  if(args.FirstOrDefault()=="--hub"){HubChecks.Run(args);return;}
  var root=Path.Combine(Path.GetTempPath(),"manager-check-"+Guid.NewGuid());
  string bin=Path.Combine(root,"bin","64bit");Directory.CreateDirectory(bin);
  foreach(string file in new[]{"obs64.exe","obs.dll"})File.Copy(Path.Combine(args[0],"bin","64bit",file),Path.Combine(bin,file));
  File.WriteAllText(Path.Combine(root,"portable_mode.txt"),"");
  var engine=new Engine(root);
  var all=Package.Catalog();
  foreach(var pair in new[]{("—","설치"),("2.1.3","업데이트"),("2.1.4","재설치"),("2.2.0","상위 버전")})
   Assert(Manager.DeckAction(pair.Item1,"2.1.4")==pair.Item2,"Stream Deck "+pair.Item2);
  var deckProduct=all.Single(x=>x.Name=="SJ-Controller Pro");
  var deckPackage=Path.Combine(args[1],"..","Standalone","SJ-Controller-Pro-v"+deckProduct.Version,deckProduct.Asset);
  Online.CheckDeck(deckPackage,deckProduct);
  Assert(true,"Stream Deck package SHA / UUID / version");
  try{Online.CheckDeck(deckPackage,deckProduct with{Version="0.0.0"});throw new Exception("wrong deck version");}
  catch(InvalidDataException){Assert(true,"reject incorrect Stream Deck version");}
  if(args.Length>3){
   var feedCheck=Online.CatalogUpdate().GetAwaiter().GetResult();
   Assert(feedCheck.OnlineNow&&feedCheck.Products.Length==13,"public catalog 13 products");
  }
  Assert(engine.Portable&&engine.Base==root&&all.Length==12&&all.Count(p=>p.Native)==8,"clean portable OBS with 8 native + 4 external");
  var ordinary=new Engine(Path.Combine(root,"standard"));
  Assert(ordinary.Plugins==Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),"obs-studio","plugins"),"ProgramData default");
  foreach(var k in new[]{"profiles","scenes"}){
   var path=Path.Combine(engine.Basic,k,"QA","settings.ini");Directory.CreateDirectory(Path.GetDirectoryName(path)!);
   File.WriteAllText(path,"개인 설정");string bak=engine.BackupSettings(k);File.WriteAllText(path,"changed");
   engine.RestoreSettings(k,bak);
   Assert(File.ReadAllText(path)=="개인 설정"&&Directory.GetFiles(engine.Archive,k+"-*.sjbak").Length==2,k+" backup before restore");
   File.WriteAllText(bak,"corrupted");
   try{engine.RestoreSettings(k,bak);throw new Exception("bad restore");}catch(System.Security.Cryptography.CryptographicException){}
   Assert(File.ReadAllText(path)=="개인 설정",k+" corrupt protected");
  }
  foreach(var p in all)Assert(Online.Entries(p,Online.Included[p.Name]).Length>=(p.Name is TallyHub.Name or TallySetup.BridgeName?1:2),p.Name+" embedded history");
  foreach(var p in all.Where(p=>p.Native)){
   Assert(engine.Installed(p)=="—",p.Name+" missing");
   string zip=Path.Combine(args[1],p.Asset);
   if(p.Name=="SJ-Media Cue"){
    var old=Path.Combine(engine.Plugins,p.Legacy);Directory.CreateDirectory(old);
    File.WriteAllText(Path.Combine(old,p.Legacy+".dll"),"old");
    var cfg=Path.Combine(engine.Config,"plugin_config",p.Legacy);Directory.CreateDirectory(cfg);
    File.WriteAllText(Path.Combine(cfg,"settings.json"),"old settings");
    try{engine.Migrate(p with{Hash=""},zip);throw new Exception("bad migration");}catch(Exception ex)when(ex.Message=="해시 불일치"){}
    Assert(Directory.Exists(old),"legacy preserved");
    engine.Migrate(p,zip);
    Assert(!Directory.Exists(old)&&File.ReadAllText(Path.Combine(engine.Config,"plugin_config",p.Module,"settings.json"))=="old settings","legacy migration");
   }else engine.Install(p,zip);
   Assert(engine.Installed(p)==p.Version&&Engine.Sha(engine.Binary(p))==p.Dll,p.Name+" install");
   bool rejected=false;
   try{engine.Install(p with{Hash=""},zip);}catch(InvalidOperationException){throw;}catch(Exception ex){rejected=ex.Message.Contains("SHA-256");}
   Assert(rejected&&Engine.Sha(engine.Binary(p))==p.Dll,p.Name+" bad hash");
   File.WriteAllText(Path.Combine(engine.Folder(p),"qa.txt"),"original");
   engine.Install(p,zip);
   var backup=engine.History(p).Single();
   engine.Restore(p,backup);
   Assert(File.ReadAllText(Path.Combine(engine.Folder(p),"qa.txt"))=="original",p.Name+" rollback");
   File.WriteAllText(Path.Combine(backup.Dir,"files","qa.txt"),"damaged");
   rejected=false;
   try{engine.Restore(p,backup);}catch(Exception ex){rejected=ex.Message.Contains("무결성");}
   Assert(rejected,p.Name+" corrupt backup");
  }
  var live=new Engine(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"obs-studio"));
  foreach(var probe in all.Where(p=>p.Native)){
   var actual=live.Inspect(probe);
   Console.WriteLine($"READONLY {probe.Name} {actual.Label}");
   if(probe.Module is "sj-media-cue" or "sj-multiview")Console.WriteLine(actual.Details);
  }
  foreach(var p in all.Where(p=>p.Native)){
   var path=engine.Binary(p);string zip=Path.Combine(args[1],p.Asset);
   Assert(engine.Inspect(p).Status==Health.Match,p.Module+" exact");
   var refData=Engine.Reference(p,zip);
   Assert(refData.Stamp==p.Stamp&&refData.Dll==p.Dll&&refData.Required.SequenceEqual(p.Required),p.Module+" trusted reference");
   var bytes=File.ReadAllBytes(path);
   int at=BitConverter.ToInt32(bytes,60)+8;
   BitConverter.GetBytes(p.Stamp-100).CopyTo(bytes,at);
   using(var pe=new System.Reflection.PortableExecutable.PEReader(new MemoryStream(bytes))){
    var dbg=pe.PEHeaders.PEHeader!.DebugTableDirectory;
    if(dbg.Size>0&&pe.PEHeaders.TryGetDirectoryOffset(dbg,out int offset))
      for(int j=offset+4;j<offset+dbg.Size;j+=28)
       if(BitConverter.ToInt32(bytes,j)==p.Stamp)BitConverter.GetBytes(p.Stamp-100).CopyTo(bytes,j);
   }
   File.WriteAllBytes(path,bytes);
   Assert(engine.Inspect(p).Status==Health.Timestamp,p.Module+" timestamp");
   var last=bytes.Length-1;bytes[last]^=1;File.WriteAllBytes(path,bytes);
   Assert(engine.Inspect(p).Status==Health.Different,p.Module+" non-time change");
   engine.Install(refData,zip);
   Assert(engine.Inspect(p).Status==Health.Match,p.Module+" same version repair");
   File.WriteAllText(path,"bad");
   Assert(engine.Inspect(p).Status==Health.Broken,p.Module+" invalid PE");
   File.Delete(path);
   Assert(engine.Inspect(p).Status==Health.Broken,p.Module+" missing DLL");
   engine.Install(refData,zip);
   var resource=Path.Combine(engine.Folder(p),p.Required.First());
   File.Delete(resource);
   Assert(engine.Inspect(p).Status==Health.Broken,p.Module+" missing resource");
   engine.Install(refData,zip);
   Assert(engine.Inspect(p).Status==Health.Match,p.Module+" repaired resources");
   if(p.Legacy.Length>0){
    var duplicate=Path.Combine(bin,"..","..","obs-plugins","64bit",p.Legacy+".dll");
    Directory.CreateDirectory(Path.GetDirectoryName(duplicate)!);File.Copy(path,duplicate);
    Assert(engine.Inspect(p).Status==Health.Conflict,p.Module+" duplicate blocked");File.Delete(duplicate);
   }
  }
  engine.Register();Assert(engine.Registered,"launcher registration");
  engine.Register(true);Assert(engine.Registered,"existing launcher upgrade");
  var testRelease=new Package("SJ-Manager","","","sunjoo1968-design/sj-manager","v0.1.0","0.1.0","SJ-Manager-v0.1.0-OBS33-win64.zip","","");
  var pkg=Path.Combine(args[1],"..","Local","SJ-Manager-v0.2.14-OBS33-win64.zip");
  var hash=Engine.Sha(pkg);
  var sample="""[{"draft":false,"prerelease":false,"tag_name":"v0.2.14","body":"변경 내용","published_at":"2026-12-18T01:02:03Z","assets":[{"name":"SJ-Manager-v0.2.14-OBS33-win64.zip","digest":"sha256:HASH"}]}]""";
  var found=Online.ParseReleases([testRelease],sample.Replace("HASH",hash)).Single();
  Assert(found.Version=="0.2.14"&&found.Notes=="변경 내용"&&File.Exists(Online.PrepareUpdate(found,pkg,root)),"self-update package checked");
  var app=new Application();
  var w=new Manager(root);
  var type=typeof(Manager);
  var flags=BindingFlags.Instance|BindingFlags.NonPublic;
  ((Preferences)type.GetField("pref",flags)!.GetValue(w)!).Auto=false;
  w.Cache=Path.Combine(root,"test-approval");
  var target=type.GetMethod("Target",flags)!;
  ((Preferences)type.GetField("pref",flags)!.GetValue(w)!).Latest=false;
  Assert(((Package)target.Invoke(w,[all[0]])!).Name==all[0].Name,"stable channel");
  w.StoreStable(all[0],Path.Combine(args[1],all[0].Asset));
  var pinned=(Package)target.Invoke(w,[all[0]])!;
  var zipCopy=w.Fetch(pinned).GetAwaiter().GetResult();
  Assert(pinned.Hash==all[0].Hash&&Engine.Sha(zipCopy)==pinned.Hash,"pinned archive restore");
  File.Delete(zipCopy);
  File.AppendAllText(Directory.GetFiles(w.Cache,"*.zip").Single(),"tampered");
  try{w.Fetch(pinned).GetAwaiter().GetResult();throw new Exception("tampered pin accepted");}
  catch(Exception ex)when(ex.Message.Contains("손상")){Console.WriteLine("PASS stable hash rejection");}
  ((Preferences)type.GetField("pref",flags)!.GetValue(w)!).Latest=true;
  var quick=type.GetMethod("QuickActions",flags)!;
  foreach(var diagnostic in new[]{false,true}){
   foreach(var current in new[]{"—","0.0.1",all[0].Version}){
    var controls=(System.Windows.Controls.StackPanel)quick.Invoke(w,[all[0],current,current!=all[0].Version,new Diagnosis(Health.Match,"",""),diagnostic])!;
    var labels=controls.Children.Cast<System.Windows.Controls.Button>().Select(b=>b.Content.ToString()).ToArray();
    Assert(labels[0]==(current=="—"?"설치":current=="0.0.1"?"업데이트":"재설치")&&labels[1]=="다운로드"&&labels[2]=="변경내역"&&labels.Contains("상세")==diagnostic,"quick actions "+diagnostic+" "+current);
   }
  }
  w.Show();
  for(int n=0;n<4;n++){
   type.GetMethod("ShowPage",flags)!.Invoke(w,new object[]{n});w.UpdateLayout();
   var bmp=new RenderTargetBitmap((int)w.ActualWidth,(int)w.ActualHeight,96,96,PixelFormats.Pbgra32);
   bmp.Render((Visual)w.Content);
   var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bmp));
   using var o=File.Create(Path.Combine(args[2],n+".png"));png.Save(o);
  }
  type.GetMethod("ShowPage",flags)!.Invoke(w,new object[]{2});w.UpdateLayout();
  var panel=(System.Windows.Controls.StackPanel)type.GetField("body",flags)!.GetValue(w)!;
  var height=panel.ActualHeight;
  var rows=panel.Children.Count;
  var validProfile=engine.BackupSettings("profiles");for(int i=0;i<3;i++)engine.RestoreSettings("profiles",validProfile);
  type.GetMethod("ShowPage",flags)!.Invoke(w,new object[]{2});w.UpdateLayout();
  Assert(panel.Children.Count==rows&&panel.ActualHeight==height,"fixed backup list after three restores");
  var checkPopup=false;
  w.Dispatcher.BeginInvoke(new Action(()=>{
   var dialog=w.OwnedWindows.Cast<Window>().Single();dialog.UpdateLayout();
   var bmp=new RenderTargetBitmap((int)dialog.ActualWidth,(int)dialog.ActualHeight,96,96,PixelFormats.Pbgra32);
   bmp.Render((Visual)dialog.Content);var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bmp));
   using var output=File.Create(Path.Combine(args[2],"notes.png"));png.Save(output);
   checkPopup=dialog.Title.Contains("SJ-Media Cue");dialog.Close();
  }),System.Windows.Threading.DispatcherPriority.ApplicationIdle);
  type.GetMethod("Notes",flags)!.Invoke(w,new object[]{all.Single(p=>p.Name=="SJ-Media Cue"),"0.9.0",true});
  Assert(checkPopup,"release popup");
  w.Close();Console.WriteLine("PASS four views");
  if(args.Length>3){
   foreach(var p in all.Where(x=>x.Name!=TallyHub.Name&&x.Name!=TallySetup.BridgeName))Assert(Online.History(p).GetAwaiter().GetResult().Length>=(p.Name is TallyHub.Name or TallySetup.BridgeName?1:2),p.Name+" remote history");
   var deck=all.Single(x=>x.Name=="SJ-Controller Pro");
   var deckPath=Online.Verified(deck,null).GetAwaiter().GetResult();Assert(File.Exists(deckPath),"Stream Deck verified");File.Delete(deckPath);
   foreach(var p in all.Where(p=>p.Native)){
    var latest=p;

    var zip=Online.Download(latest).GetAwaiter().GetResult();
    try{
     Assert(Engine.Sha(zip)==latest.Hash,p.Name+" GitHub download");
     engine.Install(latest,zip);
     Assert(engine.Installed(latest)==latest.Version,p.Name+" downloaded install");
    }finally{File.Delete(zip);}
   }
  }
  Directory.Delete(root,true);
 }
}
