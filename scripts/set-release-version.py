#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""Stamp Windows version metadata on a STAGED Classy runtime, never LarpCity.

VS_VERSION_INFO block layout follows the Windows SDK specification. No title
resources, icons or game material are imported. Runtime code remains unchanged.
"""
import argparse, ctypes, struct
from pathlib import Path

def block(key, value=b'', kind=0, value_length=None, children=b''):
    result=bytearray(b'\0'*6+key.encode('utf-16le')+b'\0\0')
    result.extend(b'\0'*((-len(result))%4));result.extend(value)
    if children:
        result.extend(b'\0'*((-len(result))%4));result.extend(children)
    struct.pack_into('<HHH',result,0,len(result),len(value) if value_length is None else value_length,kind)
    return bytes(result)

def siblings(*items):
    result=bytearray()
    for item in items:
        result.extend(b'\0'*((-len(result))%4));result.extend(item)
    return bytes(result)

def main():
    p=argparse.ArgumentParser();p.add_argument('file',type=Path);p.add_argument('--version',default='2.0.0');a=p.parse_args()
    if a.file.name.lower()!='victory.exe':raise SystemExit('Only a staged victory.exe may be stamped')
    major,minor,patch=map(int,a.version.split('.'))
    strings={'FileDescription':'Classy '+a.version+' Original Runtime','ProductName':'Classy','FileVersion':a.version+'.0','ProductVersion':a.version,'OriginalFilename':'victory.exe','LegalCopyright':'Classy and upstream contributors; GPL-3.0-or-later','Comments':'Compatibility Preview'}
    entries=siblings(*(block(k,(v+'\0').encode('utf-16le'),1,len(v)+1) for k,v in strings.items()))
    fixed=struct.pack('<13I',0xFEEF04BD,0x10000,(major<<16)|minor,patch<<16,(major<<16)|minor,patch<<16,0x3f,0,0x40004,1,0,0,0)
    data=block('VS_VERSION_INFO',fixed,children=siblings(block('StringFileInfo',kind=1,children=block('040904B0',kind=1,children=entries)),block('VarFileInfo',kind=1,children=block('Translation',struct.pack('<HH',0x409,1200)))))
    k=ctypes.WinDLL('kernel32',use_last_error=True)
    k.BeginUpdateResourceW.argtypes=[ctypes.c_wchar_p,ctypes.c_int];k.BeginUpdateResourceW.restype=ctypes.c_void_p
    k.UpdateResourceW.argtypes=[ctypes.c_void_p,ctypes.c_void_p,ctypes.c_void_p,ctypes.c_ushort,ctypes.c_void_p,ctypes.c_uint];k.UpdateResourceW.restype=ctypes.c_int
    k.EndUpdateResourceW.argtypes=[ctypes.c_void_p,ctypes.c_int];k.EndUpdateResourceW.restype=ctypes.c_int
    h=k.BeginUpdateResourceW(str(a.file.resolve()),False)
    if not h:raise ctypes.WinError(ctypes.get_last_error())
    buf=ctypes.create_string_buffer(data)
    ok=k.UpdateResourceW(h,16,1,0x409,buf,len(data))
    error=ctypes.get_last_error()
    if not k.EndUpdateResourceW(h,not ok):raise ctypes.WinError(ctypes.get_last_error())
    if not ok:raise ctypes.WinError(error)
    print('Stamped '+a.file.name+' '+a.version+'; runtime code not modified')

if __name__=='__main__':main()
