#include <obs-module.h>
#include <obs-frontend-api.h>
#include <windows.h>
#include <filesystem>
OBS_DECLARE_MODULE()
MODULE_EXPORT const char *obs_module_description(void){return "SJ-Manager 0.2.3 | SunjooAn | OBS 33";}
MODULE_EXPORT const char *obs_module_name(void){return "SJ-Manager";}
namespace fs=std::filesystem;
extern "C" IMAGE_DOS_HEADER __ImageBase;

static fs::path modulePath(HMODULE module)
{
 wchar_t buf[32768];
 DWORD n=GetModuleFileNameW(module,buf,32768);
 if(!n||n>=32768)throw std::runtime_error("module path");
 return fs::path(buf);
}
static void launch(void *)
{
 try {
  auto exe=modulePath(reinterpret_cast<HMODULE>(&__ImageBase)).parent_path()/L"data"/L"SJ-Manager.exe";
  auto root=modulePath(nullptr).parent_path().parent_path().parent_path();
  auto cmd=L"\""+exe.wstring()+L"\" --obs \""+root.wstring()+L"\"";
  STARTUPINFOW si{};si.cb=sizeof(si);
  PROCESS_INFORMATION pi{};
  if(CreateProcessW(exe.c_str(),cmd.data(),nullptr,nullptr,FALSE,0,nullptr,exe.parent_path().c_str(),&si,&pi)){
   CloseHandle(pi.hThread);CloseHandle(pi.hProcess);
   blog(LOG_INFO,"[SJ-Manager] manual launch");
   return;
  }
 }catch(...){}
 MessageBoxW(nullptr,L"관리 프로그램을 열 수 없습니다. sj-manager 폴더 전체를 다시 설치하세요.",L"SJ-Manager",MB_ICONERROR);
}
bool obs_module_load(void)
{
 if((obs_get_version()>>24)!=33)return false;
 obs_frontend_add_tools_menu_item("SJ-Manager",launch,nullptr);
 blog(LOG_INFO,"[SJ-Manager] SunjooAn 0.2.3 | tools menu ready");
 return true;
}
