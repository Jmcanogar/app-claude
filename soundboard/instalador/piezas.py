import pathlib, sys, pefile, os
r=pathlib.Path(sys.argv[1]); fs=[f for f in r.rglob("*") if f.suffix.lower() in (".dll",".pyd",".exe")]; have={f.name.lower() for f in fs}; s32=pathlib.Path(os.environ["SystemRoot"])/"System32"
redist=("msvcp","vcruntime","vcomp","concrt","mfc","libgcc","libstdc","python"); bad={}
for f in fs:
    pe=pefile.PE(str(f),fast_load=True); pe.parse_data_directories([1])
    if pe.FILE_HEADER.Machine!=0x8664: print("no es x64:",f.name)
    for d in getattr(pe,"DIRECTORY_ENTRY_IMPORT",[]):
        x=d.dll.decode().lower()
        if x in have or x.startswith("api-ms-"): continue
        if x.startswith(redist) or not (s32/x).exists(): bad.setdefault(x,[]).append(f.name)
print(len(fs),"binarios; dependencias que faltan:",bad or "ninguna")