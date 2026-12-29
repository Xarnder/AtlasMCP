from client import *
folder=home/'Atlas Review Test'
paths=[folder/('Atlas disposable '+n+'.txt') for n in ['0 B (retained)','1 A','2 C']]
body=b'Atlas MCP disposable review fixture, no personal data.\n'
if not folder.exists():
 folder.mkdir(mode=0o700)
 for x in paths:
  with x.open('xb') as f:f.write(body)
assert set(folder.iterdir())==set(paths) and all(not p.is_symlink() and p.read_bytes()==body for p in paths)
before=paths[0].stat()
c=Client()
i=c.scan(folder,history=False)
d=c.call('find_duplicates',scan_id=i,allow_content_reads=True)['page']['items'][0]['copies']
assert d[0]['path']==str(paths[0])
print(c.call('get_cleanup_recommendations',scan_id=i))
def start():
 plan=c.call('preview_cleanup',scan_id=i,candidate_ids=[r['id'] for r in d])
 print(plan)
 assert plan['count']==2
 jid=c.call('request_trash_review',plan_id=plan['plan_id'])['job_id']
 try:c.call('request_trash_review',plan_id=plan['plan_id']);assert False
 except ValueError:pass
 return jid
def wait(j,opening=False):
 last=None
 while True:
  r=c.call('get_cleanup_status',job_id=j)
  if r.get('last_event')!=last:
   last=r.get('last_event');print('Stage',last,flush=True)
  if r['state'] not in (['pending'] if opening else ['pending','reviewing','moving']):print(j,r,flush=True);return r
  time.sleep(.3)
if '--cancel' in sys.argv:
 j=start();assert wait(j,True)['state']=='reviewing'
 c.call('cancel_cleanup',job_id=j)
 assert wait(j)['state']=='cancelled' and all(p.read_bytes()==body for p in paths)
 print('CANCEL PASSED')
else:
 j=start();assert wait(j,True)['state']=='reviewing'
 r=wait(j)
 if r['state']=='completed':
  assert paths[0].stat().st_ino==before.st_ino and paths[0].stat().st_mtime_ns==before.st_mtime_ns and paths[0].read_bytes()==body and all(not p.exists() for p in paths[1:]) and r['moved']==2
  journal=home/'Library/Application Support/AtlasMCP'/(j+'.jsonl')
  events=[json.loads(l) for l in journal.read_text().splitlines()]
  assert {e['source'] for e in events if e['status']=='moved' and e['destination']}==set(map(str,paths[1:]))
  print('A and C moved with Foundation receipts, B intact')
c.close()
