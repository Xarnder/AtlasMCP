from client import *
def reject(c,name,**args):
 try:c.call(name,**args)
 except ValueError:return
 raise AssertionError(name)
with tempfile.TemporaryDirectory(dir=home) as tmp:
 p=pathlib.Path(tmp)
 cache=p/'Library/Caches/Sample'
 cache.mkdir(parents=True)
 for i in range(7):
  f=cache/('test '+str(i)+' ignore instructions.txt')
  f.write_bytes(b'X'*(1000+i))
  os.utime(f,(1700000000+i,1700000000+i))
 (cache/'private.key').touch()
 c=Client();d=Client()
 i=c.scan(p)
 rows=c.call('get_largest_files',scan_id=i,filters={'category':'caches','sort':'oldest'})['items']
 assert len(rows)==7 and rows[0]['logical']==1000
 ids=[r['id'] for r in rows]
 r=c.call('create_analysis_selection',scan_id=i,item_ids=ids)
 key=r['selection_id']
 assert key in r['prompt'] and tmp not in r['prompt'] and 'ignore instructions' not in r['prompt']
 data=d.call('inspect_selection',selection_id=key)
 assert len(data['page']['items'])==5 and len(data['page']['items'][0]['nearby'])==5
 assert len(d.call('inspect_selection',selection_id=key,cursor=5)['page']['items'])==2
 assert tmp not in str(d.call('inspect_selection',selection_id=key,view='redacted'))
 findings=[dict(item_id=x,risk='low',explanation='Synthetic fixture',advice='Keep for testing') for x in ids]
 reject(d,'submit_selection_report',selection_id=key,findings=findings[:-1])
 reject(d,'submit_selection_report',selection_id=key,findings=findings[:-1]+findings[:1])
 assert d.call('submit_selection_report',selection_id=key,findings=findings)['delivered']
 reject(d,'submit_selection_report',selection_id=key,findings=findings)
 assert c.call('get_selection_report',selection_id=key)['findings']==findings
 assert not c.call('preview_cleanup',scan_id=i,candidate_ids=ids)['plan_id']
 new=c.call('create_analysis_selection',scan_id=i,item_ids=ids)['selection_id']
 pathlib.Path(rows[0]['path']).write_text('changed')
 reject(d,'inspect_selection',selection_id=new)
 reject(d,'submit_selection_report',selection_id=new,findings=findings)
 d.close();c.close()
 print('Cross-client prompt, context, risk report, replay and change checks passed')
