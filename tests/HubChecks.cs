using System.IO;
namespace SJ;
static class HubChecks {
 public static void Run(string[] args){
  if(Engine.Running||TallyHub.Running)throw new Exception("Run hub tests in isolation");
  var p=Online.ReadFeed(File.ReadAllBytes(args[1])).Single(x=>x.Name==TallyHub.Name);
  var zip=args[2]=="online"?Online.Verified(p,null).GetAwaiter().GetResult():args[2];
  var root=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"SJ-Hub-"+Guid.NewGuid())).FullName;
  string PathOf(string n)=>Path.Combine(root,n);
  string[] files=["vtally-server-obs.exe","vtally-web-obs.exe"];
  foreach(var f in files)File.Copy(Path.Combine(args[3],f),PathOf(f));
  foreach(var f in new[]{"wifi-tally.json","vtally-web-options.json","custom.ini"})File.WriteAllText(PathOf(f),"사용자 설정 "+Guid.NewGuid());
  var before=Directory.GetFiles(root).ToDictionary(x=>x,Engine.Sha);
  var v=TallyHub.Installed(root);
  void Check(bool ok,string label){if(!ok)throw new Exception(label);Console.WriteLine("PASS "+label);}
  bool Rejected(Package pkg){
   try{TallyHub.Update(pkg,zip,root,v);return false;}catch(IOException){return true;}
  }
  Check(Rejected(p with{Hash=new string('0',64)}),"bad hash rejected");
  using(var handle=File.Open(PathOf(files[1]),FileMode.Open,FileAccess.Read,FileShare.Read))
   Check(Rejected(p),"locked tray prevents update");
  Check(Directory.GetDirectories(root,"SJ-Backup-*").Any(d=>File.Exists(Path.Combine(d,files[0]))),"replacement started before lock failure");
  Check(before.All(x=>Engine.Sha(x.Key)==x.Value),"rollback and settings");
  var backup=TallyHub.Update(p,zip,root,v);
  Check(!TallySetup.Missing(root),"missing firmware folder restored");
  Check(TallyHub.Installed(root).ToString()==p.Version,"version");
  Check(files.All(f=>Engine.Sha(Path.Combine(backup,f))==before[PathOf(f)]),"backup");
  Check(before.Where(x=>!x.Key.EndsWith(".exe")).All(x=>Engine.Sha(x.Key)==x.Value),"all settings byte-identical");
  Check(Rejected(p),"stale retry rejected");
  if(args[2]=="online")File.Delete(zip);
  Directory.Delete(root,true);
 }
}
