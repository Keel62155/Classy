// SPDX-License-Identifier: GPL-3.0-or-later
#include "core/title_finder.h"
#include <windows.h>
#include <cstdio>

int main() {
    using namespace shvi::title;
    auto* mem = static_cast<unsigned char*>(VirtualAlloc(nullptr, 65536, MEM_RESERVE | MEM_COMMIT, PAGE_READWRITE));
    if (!mem) return 1;
    auto* dos = reinterpret_cast<IMAGE_DOS_HEADER*>(mem);
    dos->e_magic = IMAGE_DOS_SIGNATURE; dos->e_lfanew = 128;
    auto* nt = reinterpret_cast<IMAGE_NT_HEADERS64*>(mem + 128);
    nt->Signature = IMAGE_NT_SIGNATURE; nt->FileHeader.TimeDateStamp = 0x22feab13;
    nt->FileHeader.SizeOfOptionalHeader = sizeof(IMAGE_OPTIONAL_HEADER64);
    nt->OptionalHeader.Magic = IMAGE_NT_OPTIONAL_HDR64_MAGIC; nt->OptionalHeader.SizeOfImage = 65536;
    auto* imp = reinterpret_cast<IMAGE_IMPORT_DESCRIPTOR*>(mem + 4096);
    imp->Name = 8192; imp->FirstThunk = 12288;
    auto* slot = reinterpret_cast<unsigned long long*>(mem + 12288);
    *slot = 12345;
    TitleFile f; f.timeDateStamp = nt->FileHeader.TimeDateStamp; f.sizeOfImage = 65536;
    f.imageBase = reinterpret_cast<std::uintptr_t>(mem); f.importRva = 4096;
    f.importName = 8192; f.importFirstThunk = 12288; f.slots.push_back({12288, 12345});
    int checks = 0;
    auto check = [&](bool ok) { ++checks; if (!ok) { std::printf("FAIL %d\n", checks); ExitProcess(1); } };
    check(FindRunningTitle(f) == 0); // loaded header, unbound imports
    *slot = reinterpret_cast<unsigned long long>(&GetTickCount64);
    check(FindRunningTitle(f) == f.imageBase);
    imp->Name = 8193; check(FindRunningTitle(f) == 0); // file-layout lookalike
    imp->Name = 8192;
    ++f.timeDateStamp; check(FindRunningTitle(f) == 0); --f.timeDateStamp;
    DWORD old; VirtualProtect(mem + 12288, 4096, PAGE_NOACCESS, &old);
    check(FindRunningTitle(f) == 0); // unavailable import page must not fault
    VirtualProtect(mem + 12288, 4096, old, &old);
    check(FindRunningTitle(f) == f.imageBase);
    check(!ReadTitleFile(L"not-a-real-title.exe").has_value());
    VirtualFree(mem, 0, MEM_RELEASE);
    std::printf("%d title identity/import/readability checks passed\n", checks);
    return 0;
}
