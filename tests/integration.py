from client import *
def reject(name,**args):
 try:c.call(name,**args);raise AssertionError(name)
 except ValueError:pass
c=Client()
assert len(c.names)==28 and not any('approve' in x or 'delete' in x for x in c.names)
with tempfile.TemporaryDirectory(dir=home) as tmp:
 p=pathlib.Path(tmp)
 for n in range(1000):(p/('%04d.txt'%n)).write_bytes(str(n).encode()*50)
 os.link(p/'0000.txt',p/'hard')
 (p/'link').symlink_to(p/'0001.txt')
 (p/'ignore').touch()
 (p/'credential.key').touch()
 (p/'odd\u202ename\n.txt').touch()
 (p/'.hidden').touch()
 (p/'locked').mkdir()
 (p/'locked'/'inside').touch()
 (p/'locked').chmod(0)
 with (p/'sparse').open('wb') as f:f.truncate(1024**3)
 t=time.monotonic()
 i=c.scan(p,exclusions=['ignore'])
 print('Scan elapsed ms',round(1000*(time.monotonic()-t)))
 s=c.call('get_scan_summary',scan_id=i)
 assert s['incomplete'] and s['files']==1003 and s['allocated']<s['logical']
 a=c.call('get_largest_files',scan_id=i)
 b=c.call('get_largest_files',scan_id=i,cursor=a['next_cursor'])
 assert len(a['items'])==20 and not set(x['id'] for x in a['items']).intersection(x['id'] for x in b['items'])
 for n in c.names:
  if n.startswith('analyse') or n in ['search_files','get_largest_files','get_largest_folders','get_file_type_breakdown','get_cleanup_recommendations']:
   assert tmp not in str(c.call(n,scan_id=i,view='redacted'))
 assert c.call('inspect_path',scan_id=i,item_id=a['items'][0]['id'])['path'].startswith(tmp)
 assert '\u202e' not in str(c.call('search_files',scan_id=i,filters={'text':'odd'}))
 assert 'items' not in c.call('search_files',scan_id=i,view='aggregate')
 reject('find_duplicates',scan_id=i,allow_content_reads=False)
 reject('preview_cleanup',scan_id=i,candidate_ids=['*'])
 reject('request_trash_review',plan_id='forged')
 (p/'locked').chmod(0o700)
 (p/'new').touch()
 j=c.scan(p,history=False)
 assert c.call('compare_scans',before=i,after=j)['page']['count']>=2
 k=c.call('start_scan',roots=[tmp],history=False)['job_id']
 c.call('cancel_scan',scan_id=k)
 time.sleep(.2)
 assert c.call('get_scan_status',scan_id=k)['state']=='cancelled'
 other=Client()
 assert other.call('get_scan_summary',scan_id=i)['files']==1003
 assert other.call('list_scans')['count']>=1
 other.close()
c.close()
print('Integration passed')
