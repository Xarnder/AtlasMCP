import ctypes,tempfile,pathlib
home=pathlib.Path.home()
lib=ctypes.CDLL(str((home/'.local/bin/atlas-mcp').resolve().parent/'libguard.dylib'))
with tempfile.TemporaryDirectory(dir=home) as tmp:
 root=pathlib.Path(tmp)/'Library/Caches'
 chrome=root/'Google/Chrome/Default/Cache/Cache_Data'
 pip=root/'pip/http-v2/a/b/c/d/e'
 chrome.mkdir(parents=True);pip.mkdir(parents=True)
 def policy(p):return lib.cachekind(bytes(p),tmp.encode())
 for path,witness,kind in [(chrome/'123456789abcdef0_0',chrome/'index',1),(pip/('abcde'+'1'*51+'.body'),pip/('abcde'+'1'*51),2)]:
  path.write_bytes(b'cache')
  assert policy(path)==0
  witness.write_bytes(b'example metadata')
  assert policy(path)==kind,(path,policy(path))
  stamp=ctypes.create_string_buffer(512)
  assert lib.fingerprint(bytes(path),tmp.encode(),stamp)==1
  witness.unlink();witness.symlink_to(path)
  assert policy(path)==0
 for f in ['state.vscdb','state.vscdb-shm','index','unknown.txt','data_0','0000000000000000_0.txt']:
  assert policy(chrome/f)==0
 print('Synthetic cache policy passed')
