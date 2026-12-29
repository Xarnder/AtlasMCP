import json,subprocess,signal
signal.alarm(60)
p=subprocess.Popen(['codex','app-server','--listen','stdio://'],stdin=subprocess.PIPE,stdout=subprocess.PIPE,stderr=subprocess.DEVNULL,text=True)
def send(i,m,params):
 req=dict(method=m,params=params)
 if i:req['id']=i
 p.stdin.write(json.dumps(req)+'\n');p.stdin.flush()
 if not i:return
 while True:
  line=p.stdout.readline()
  if not line:raise RuntimeError('app-server closed')
  x=json.loads(line)
  if x.get('id')==i:
   if 'error' in x:raise RuntimeError(x['error']['message'][:180])
   return x['result']
try:
 send(1,'initialize',dict(clientInfo=dict(name='atlas_verification',version='1'),capabilities=dict(experimentalApi=True)))
 send(None,'initialized',{})
 thread=send(2,'thread/start',{'ephemeral':True})['thread']['id']
 status=send(3,'mcpServerStatus/list',{'threadId':thread})
 atlas=next(x for x in status['data'] if x['name']=='atlas')
 print('Tools discovered by Codex app-server',len(atlas['tools']))
 r=send(4,'mcpServer/tool/call',dict(threadId=thread,server='atlas',tool='get_server_health',arguments={'view':'redacted'}))
 print('Codex health',str(r)[:500])
 assert '1.2.0' in str(r)
 import sys,runpy,client
 if '--selection' in sys.argv:
  import tempfile,pathlib
  gui=client.Client()
  with tempfile.TemporaryDirectory(dir=pathlib.Path.home()) as folder:
   root=pathlib.Path(folder)
   for n in ['A','B']:(root/n).write_text('Synthetic Atlas selection')
   i=gui.scan(root)
   item=gui.call('get_largest_files',scan_id=i)['items'][0]['id']
   key=gui.call('create_analysis_selection',scan_id=i,item_ids=[item])['selection_id']
   context=send(5,'mcpServer/tool/call',dict(threadId=thread,server='atlas',tool='inspect_selection',arguments={'selection_id':key}))['structuredContent']
   assert context['page']['items'][0]['sibling_count']==1
   findings=[dict(item_id=item,risk='uncertain',explanation='Synthetic selection',advice='Keep for testing')]
   receipt=send(6,'mcpServer/tool/call',dict(threadId=thread,server='atlas',tool='submit_selection_report',arguments={'selection_id':key,'findings':findings}))
   assert receipt['structuredContent']['delivered']
   assert gui.call('get_selection_report',selection_id=key)['findings']==findings
   print('Codex selection handoff passed')
  gui.close()
 if '--live' in sys.argv:
  signal.alarm(650)
  class CodexClient(client.Client):
   def __init__(self):self.n=5
   def call(self,name,**args):
    self.n+=1
    r=send(self.n,'mcpServer/tool/call',dict(threadId=thread,server='atlas',tool=name,arguments=args))
    if r.get('isError'):raise ValueError(r['content'])
    return r['structuredContent']
   def close(self):pass
  client.Client=CodexClient
  runpy.run_path('tests/live.py')
finally:
 p.stdin.close()
 try:p.wait(4)
 except subprocess.TimeoutExpired:p.terminate()
