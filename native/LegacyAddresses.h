#pragma once
#include <windows.h>
#include <cstdint>
#include <string>
// Private control ID; keep existing SDR API 11 / exported Start11 semantics.
inline constexpr int LegacyHdrDx11Api=111;
// Architecture-neutral RVAs, validated against the loaded module image before
// use. The helper owns this mapping only while starting a capture connection.
struct LegacyAddress {wchar_t module[32];DWORD stamp,imageBytes,rva,kind,slot;};
struct LegacyAddressTable {DWORD magic,count;LegacyAddress entries[64];};
inline std::wstring LegacyAddressName(DWORD pid){return L"Local\\SnapRec.Legacy.Addresses."+std::to_wstring(pid);}
