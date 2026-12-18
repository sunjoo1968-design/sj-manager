using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;

namespace SJ;

public enum Health { Match, Timestamp, Upgrade, Newer, Different, Broken, Conflict, Missing, Unverified }
public record Diagnosis(Health Status,string Label,string Details);

public sealed partial class Engine {
 internal static bool ValidModule(byte[] bytes){
  try{
   using var pe=new PEReader(new MemoryStream(bytes,false));
   var h=pe.PEHeaders;
   return h.CoffHeader.Machine==Machine.Amd64&&h.IsDll&&h.PEHeader?.Magic==PEMagic.PE32Plus&&
          h.SectionHeaders.Length>0&&h.SectionHeaders.All(s=>s.PointerToRawData>=0&&s.SizeOfRawData>=0&&
          (long)s.PointerToRawData+s.SizeOfRawData<=bytes.Length);
  }catch(Exception ex)when(ex is BadImageFormatException or IOException or ArgumentException or OverflowException){return false;}
 }
 // Only substitute linked PE timestamps on a private copy. No other field is ignored.
 internal static bool OnlyTimeDiffers(byte[] bytes,Package p,out int stamp){
  stamp=0;
  if(p.Stamp==0||p.Dll.Length!=64||!ValidModule(bytes))return false;
  try{
   using var pe=new PEReader(new MemoryStream(bytes,false));
   var h=pe.PEHeaders;
   stamp=h.CoffHeader.TimeDateStamp;
   if(stamp==p.Stamp||stamp==0)return false;
   byte[] copy=(byte[])bytes.Clone();
   BinaryPrimitives.WriteInt32LittleEndian(copy.AsSpan(h.CoffHeaderStartOffset+4,4),p.Stamp);
   var dbg=h.PEHeader!.DebugTableDirectory;
   if(dbg.Size!=0){
    if(dbg.Size<0||dbg.Size%28!=0||!h.TryGetDirectoryOffset(dbg,out var start)||start<0||start>bytes.Length-dbg.Size)return false;
    for(int offset=start+4;offset<start+dbg.Size;offset+=28){
     var field=copy.AsSpan(offset,4);
     if(BinaryPrimitives.ReadInt32LittleEndian(field)==stamp)BinaryPrimitives.WriteInt32LittleEndian(field,p.Stamp);
    }
   }
   return Convert.ToHexString(SHA256.HashData(copy))==p.Dll;
  }catch(Exception e)when(e is BadImageFormatException or ArgumentException or IOException or OverflowException){return false;}
 }
 static string TimeText(int stamp)=>DateTimeOffset.FromUnixTimeSeconds((uint)stamp).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
 public static Package Reference(Package p,string zipPath){
  using var file=File.OpenRead(zipPath);
  if(Convert.ToHexString(SHA256.HashData(file))!=p.Hash)throw new Exception("공식 ZIP 해시 불일치");
  file.Position=0;
  using var zip=new ZipArchive(file,ZipArchiveMode.Read);
  var prefix="plugins/"+p.Module+"/";
  var e=zip.GetEntry(prefix+p.Module+".dll")??throw new Exception("공식 DLL 누락");
  if(e.Length>128*1024*1024)throw new Exception("DLL 용량 확인 필요");
  using var data=new MemoryStream();using(var src=e.Open())src.CopyTo(data);
  var hash=Convert.ToHexString(SHA256.HashData(data.ToArray()));
  if(p.Dll!=""&&p.Dll!=hash)throw new Exception("공식 DLL 기준 해시 불일치");
  data.Position=0;using var pe=new PEReader(data);
  return p with{Dll=hash,Stamp=pe.PEHeaders.CoffHeader.TimeDateStamp,
   Required=zip.Entries.Where(a=>a!=e&&a.Name!=""&&a.FullName.StartsWith(prefix,StringComparison.Ordinal))
    .Select(a=>a.FullName[prefix.Length..]).Where(s=>!s.Contains("..")&&!s.Contains(':')&&!Path.IsPathRooted(s)).ToArray()};
 }
 public Diagnosis Inspect(Package p){
  var path=Binary(p);
  var other=Conflicts(p);
  string detail=$"대상 버전   {p.Version}\n설치 위치   {path}\n";
  Diagnosis Result(Health status,string label,string description)=>new(status,label,detail+"\n"+description);
  if(other.Length>0)return Result(Health.Conflict,File.Exists(path)||other.Length>1?"중복 설치":"구형 경로",string.Join("\n",other)+"\n경로를 먼저 정리하세요. 자동으로 삭제하지 않습니다.");
  if(!Directory.Exists(Folder(p)))return Result(Health.Missing,"미설치","플러그인 관리에서 설치할 수 있습니다.");
  if(!File.Exists(path))return Result(Health.Broken,"오류 · DLL 누락","기존 파일을 백업한 뒤 공식판으로 복구하세요.");
  try{
   Guard(Folder(p));
   if(new FileInfo(path).Length>128*1024*1024||new FileInfo(path).LinkTarget!=null)return Result(Health.Unverified,"확인 필요","파일 크기 또는 연결 경로를 확인하세요.");
   var bytes=File.ReadAllBytes(path);
   var hash=Convert.ToHexString(SHA256.HashData(bytes));
   var version=Installed(p);
   detail+=$"설치 버전   {version}\n설치 DLL SHA-256\n{hash}\n공식 DLL SHA-256\n{(p.Dll==""?"아직 비교하지 않음":p.Dll)}\n";
   if(!ValidModule(bytes))return Result(Health.Broken,"오류 · DLL 손상","Windows x64 DLL 형식 또는 섹션 범위가 올바르지 않습니다.");
   var match=hash==p.Dll;
   bool time=OnlyTimeDiffers(bytes,p,out int stamp);
   if(!match&&!time&&Version.TryParse(version,out var local)&&local!=Version.Parse(p.Version)){
    bool older=local<Version.Parse(p.Version);
    return Result(older?Health.Upgrade:Health.Newer,older?"업데이트 가능":"상위 버전","서로 다른 버전입니다. 플러그인 관리에서 대상 버전을 확인하세요.");
   }
   var missing=p.Required.Where(s=>!File.Exists(Path.Combine(Folder(p),s))).ToArray();
   if(missing.Length>0)return Result(Health.Broken,"오류 · 파일 누락","배포 파일 누락\n"+string.Join("\n",missing));
   if(match)return Result(Health.Match,"정상 · DLL 일치","공식 배포판과 DLL 전체 해시가 일치합니다.");
   if(time)return Result(Health.Timestamp,"정상 · 동일 코드",$"빌드 시각만 다릅니다. 재설치할 필요가 없습니다.\n설치본   {TimeText(stamp)}\n공식판   {TimeText(p.Stamp)}\n시각을 제외한 모든 바이트가 일치합니다.");
   if(p.Dll=="")return Result(Health.Unverified,"기준 확인 필요","공식 ZIP을 받아 설치하지 않고 비교할 수 있습니다.");
   return Result(Health.Different,"확인 필요 · DLL 차이","빌드 시각만으로 설명되지 않는 차이가 있습니다. 별도 제작본인지 확인한 뒤 공식판 복구를 선택하세요.");
  }catch(Exception e)when(e is IOException or UnauthorizedAccessException){return Result(Health.Unverified,"검사 불가",e.Message);}
 }
}

public partial class Manager {
 readonly Dictionary<string,Package> references=new();
 Package Baseline(Package p)=>references.GetValueOrDefault(p.Hash,p);
 bool CanRepair(Package p,Diagnosis d)=>!Engine.Running&&engine.ObsVersion.StartsWith("33.")&&p.Hash.Length==64&&
   !pref.Hold.Contains(p.Name)&&d.Status is Health.Match or Health.Timestamp or Health.Different or Health.Broken;
 static string Tint(Health h)=>h switch{
  Health.Match or Health.Timestamp=>Green,Health.Conflict or Health.Broken=>"#FF8694",
  Health.Upgrade=>"#83B8FF",Health.Newer or Health.Missing=>Gray,_=>Gold
 };
 void Repair(Package p,Diagnosis d){
  if(!CanRepair(p,d))return;
  var current=engine.Installed(p);
  if(!Confirm($"{p.Name}   {current} → {p.Version}\n{d.Label}\n\n현재 모듈 폴더 전체를 백업하고 검증한 공식 배포 파일로 교체합니다. 모듈 안에 추가한 파일은 백업에만 남습니다. 장면·프로필·플러그인 설정 폴더는 변경하지 않습니다.\n\n{engine.Folder(p)}\n\n진행할까요?"))return;
  Work("공식판 검증 중…",async ()=>{
   var path=await Fetch(p);
   try{
    var verified=await Task.Run(()=>{
     var reference=Engine.Reference(p,path);
     if(engine.Installed(p)!=current||engine.Inspect(p)!=d)throw new Exception("설치 상태가 바뀌었습니다. 다시 검사하세요.");
     engine.Install(reference,path);
     var after=engine.Inspect(reference);
     if(after.Status!=Health.Match)throw new Exception("재검사 필요 · "+after.Label);
     return reference;
    });
    references[p.Hash]=verified;
    selection.Remove(p.Name);
    foot.Text=p.Name+" v"+p.Version+" 공식판 복원 완료 · DLL 일치";
    results.Clear();results.Add(foot.Text);
   }finally{File.Delete(path);}
  });
 }
 void Details(Package p,Diagnosis d){
  var w=Modal(p.Name+" · DLL 진단",770,550);
  var panel=new DockPanel{Margin=new Thickness(20),Background=Background};
  var title=Box(Text(p.Name+"    "+d.Label,19,Tint(d.Status),true));DockPanel.SetDock(title,Dock.Top);panel.Children.Add(title);
  var action=Btn(d.Status is Health.Match or Health.Timestamp?"동일 버전 재설치":"공식판 복구",()=>{w.Close();Repair(p,d);},true);
  action.IsEnabled=CanRepair(p,d);
  var buttons=Line(Btn("닫기",w.Close),Btn("백업 및 복구",()=>{w.Close();ShowPage(2);}),action);
  DockPanel.SetDock(buttons,Dock.Bottom);panel.Children.Add(buttons);
  panel.Children.Add(new ScrollViewer{VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=Text(d.Details,14)});
  w.Content=panel;w.ShowDialog();
 }
 void DiagnosticRow(Package p,List<string> report){
  var d=engine.Inspect(p);
  var cur=installed[p.Name]=engine.Installed(p);
  bool allow=!pref.Hold.Contains(p.Name)&&engine.Conflicts(p).Length==0&&p.Hash.Length==64&&
   (cur=="—"||Version.TryParse(cur,out var v)&&(v<Version.Parse(p.Version)||v>Version.Parse(p.Version)&&!pref.Latest&&File.Exists(Metadata(p))));
  report.Add($"{p.Name}   {d.Label}\n{d.Details}\n");
  var buttons=QuickActions(p,cur,allow,d,true);
  if(p.Dll==""&&d.Status!=Health.Conflict){
   var compare=Btn("공식판 비교",()=>Work("기준 파일 확인 중",async ()=>{
    var zip=await Fetch(p);
    try{references[p.Hash]=Engine.Reference(p,zip);foot.Text=p.Name+" 공식판 비교 완료";}
    finally{File.Delete(zip);}
   }));compare.IsEnabled=p.Hash.Length==64;buttons.Children.Add(compare);
  }
  else if(d.Status==Health.Conflict&&engine.Conflicts(p).Length==1&&!Directory.Exists(engine.Folder(p))&&!pref.Hold.Contains(p.Name)){
   var move=Btn("경로 이전",()=>Migrate(p,engine.Conflicts(p).Single()));move.IsEnabled=!Engine.Running;buttons.Children.Add(move);
  }
  Add(Box(Pair(Text(p.Name+"    "+d.Label,14,Tint(d.Status),true),buttons),Pane,8));
 }
}
