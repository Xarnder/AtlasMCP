from client import *
import uuid
c=Client()
store=home/'Library/Application Support/AtlasMCP'
job=uuid.uuid4().hex
file=store/(job+'.jsonl')
with file.open('x') as out:
 os.chmod(file,0o600)
 for i,state in enumerate(['moved','uncertain','untouched']):
  print(json.dumps(dict(id=str(i),status=state,bytes=55)),file=out)
 out.write('{"incomplete":')
try:
 r=c.call('get_cleanup_status',job_id=job)
 assert r['state']=='partial' and r['moved']==1 and r['uncertain']==1 and r['untouched']==1 and r['bytes_moved']==55
 assert c.call('get_cleanup_status',job_id=job)==r
 assert c.call('get_cleanup_status',job_id=job,view='aggregate').get('outcomes') is None
finally:file.unlink()
with tempfile.TemporaryDirectory(dir=home) as tmp:
 p=pathlib.Path(tmp)
 for name in ['a','b','c']:
  (p/name).write_text('equal')
 (p/'alias').symlink_to(p)
 (p/'pkg.app').mkdir()
 (p/'pkg.app'/'inside').write_text('test')
 try:c.call('start_scan',roots=[str(p/'alias')]);assert False
 except ValueError:pass
 i=c.scan(p,history=False)
 assert c.call('get_scan_summary',scan_id=i)['logical']==19
 assert c.call('get_largest_files',scan_id=i)['count']==3
 c.call('find_duplicates',scan_id=i,allow_content_reads=True)
 folder=next(x for x in c.call('get_largest_folders',scan_id=i)['items'] if x['path']==str(p))
 (p/'future').write_text('equal')
 plan=c.call('preview_cleanup',scan_id=i,candidate_ids=[folder['id']])
 assert plan['count']==0 and len(plan['excluded'])==3
 j=c.scan(p,packages=True,history=False)
 assert c.call('get_largest_files',scan_id=j)['count']==5
c.close()
print('Interrupted journal, frozen expansion, unsupported roots and package tests passed')
