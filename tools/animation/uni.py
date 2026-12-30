import sys,mmap,os
import ctypes
ctypes.WinDLL("C:/Program Files/Blender Foundation/Blender 4.3/python3.dll")
for _x in("vcruntime140","vcruntime140_1","msvcp140"): ctypes.WinDLL("C:/Program Files/Blender Foundation/Blender 4.3/blender.crt/"+_x+".dll")
sys.path.insert(0,os.path.join(os.path.dirname(os.path.abspath(__file__)),'..','pylibs'))
from unittest.mock import MagicMock
sys.modules["astc_encoder"]=MagicMock()
import UnityPy
from UnityPy.files import SerializedFile
from UnityPy.streams import EndianBinaryReader
D=r'C:\Program Files (x86)\Steam\steamapps\common\Blue Prince\BLUE PRINCE_Data'
_c={}
env=UnityPy.Environment()
def openf(n):
    if n not in _c:
        f=open(os.path.join(D,n),'rb'); m=mmap.mmap(f.fileno(),0,access=mmap.ACCESS_READ)
        sf=SerializedFile(EndianBinaryReader(memoryview(m)),env,name=n); _c[n]=sf; env.files[n]=sf
    return _c[n]
