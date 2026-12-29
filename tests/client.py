import subprocess,json,os,time,pathlib,sys,tempfile
home=pathlib.Path.home()
exe=os.environ.get('ATLAS',str(home/'.local/bin/atlas-mcp'))
class Client:
 def __init__(self):
  self.p=subprocess.Popen([exe],stdin=subprocess.PIPE,stdout=subprocess.PIPE,env={'HOME':str(home),'PATH':'/usr/bin:/bin'},text=True)
  self.n=0
  print(self.send('initialize',dict(protocolVersion='2025-06-18',clientInfo=dict(name='local-tests',version='1'),capabilities={}))['serverInfo'])
  self.send('notifications/initialized',{},True)
  self.names=[x['name'] for x in self.send('tools/list',{})['tools']]
  print(len(self.names),self.names)
 def send(self,m,args,notify=False):
  self.n+=1
  x=dict(jsonrpc='2.0',method=m,params=args)
  if not notify:x['id']=self.n
  self.p.stdin.write(json.dumps(x)+'\n');self.p.stdin.flush()
  if notify:return
  while True:
   line=self.p.stdout.readline()
   assert line,'unexpected EOF'
   r=json.loads(line)
   if r.get('id')==self.n:
    assert 'error' not in r,r
    return r['result']
 def call(self,name,**kwargs):
  r=self.send('tools/call',dict(name=name,arguments=kwargs))
  if r.get('isError'):raise ValueError(r['content'])
  return json.loads(r['content'][0]['text'])
 def scan(self,path,**opts):
  i=self.call('start_scan',roots=[str(path)],**opts)['job_id']
  while True:
   s=self.call('get_scan_status',scan_id=i)
   if s['state']!='running':print(s);return i
   time.sleep(.025)
 def close(self):
  self.p.stdin.close();self.p.wait(5)
if __name__=='__main__':
 c=Client()
 print(c.call('get_server_health'))
 print(str(c.call('get_storage_overview'))[:300])
 with tempfile.TemporaryDirectory(dir=home) as path:
  for name in ['A','B','C']: (pathlib.Path(path)/name).write_text('test')
  i=c.scan(path,history=False)
  print(c.call('get_largest_files',scan_id=i))
  print(c.call('find_duplicates',scan_id=i,allow_content_reads=True))
 c.close()
