using System.IO;
namespace SJ;
static class SetupChecks {
 public static void Run(string[] args){
  var root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"sj-setup-"+Guid.NewGuid())).FullName;
  var bin=Directory.CreateDirectory(Path.Combine(root,"bin","64bit")).FullName;
  foreach(var n in new[]{"obs64.exe","obs.dll"})File.Copy(Path.Combine(args[1],"bin","64bit",n),Path.Combine(bin,n));
  File.WriteAllText(Path.Combine(root,"portable_mode.txt"),"");
  var e=new Engine(root);
  var hub=Path.Combine(root,"사용자 허브");
  string bridge=TallySetup.Bridge(e);
  void Install(string path)=>TallySetup.Install(e,path,args[2],TallySetup.Digest);
  void Assert(bool ok,string name){if(!ok)throw new Exception(name);Console.WriteLine("PASS "+name);}
  try{
   if(!e.Portable||!bridge.StartsWith(root))throw new Exception("portable only");
   try{TallySetup.Install(e,hub,args[2],"INVALID");throw new Exception("invalid hash");}catch(InvalidDataException){}
   Assert(!Directory.Exists(hub)&&!Directory.Exists(bridge),"bad package leaves no install");
   Directory.CreateDirectory(hub);
   Install(hub);
   Assert(TallySetup.HasBridge(e)&&TallyHub.Installed(hub)==new Version(1,9,1)&&File.Exists(Path.Combine(bridge,"data","manifest.json")),"fresh OBS 33 bridge and hub");
   var saved=new Dictionary<string,string>();
   foreach(var file in new[]{"wifi-tally.json","vtally-web-options.json","custom.ini","firmware/user.bin"}){
    var path=Path.Combine(hub,file);Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    File.WriteAllText(path,Guid.NewGuid().ToString());saved[path]=Engine.Sha(path);
   }
   var config=Path.Combine(bridge,"custom.json");
   File.WriteAllText(config,"test");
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
