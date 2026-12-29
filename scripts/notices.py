import sys,json,pathlib,xml.etree.ElementTree as ET
data=json.loads(pathlib.Path(sys.argv[1] if len(sys.argv)>1 else 'server/obj/project.assets.json').read_text())
packages=pathlib.Path(next(iter(data['packageFolders'])))
for key,entry in sorted(data['libraries'].items()):
 if entry['type']!='package':continue
 folder=packages/entry['path']
 spec=ET.parse(next(folder.glob('*.nuspec')))
 print(key)
 for field in ('authors','copyright','license','licenseUrl','projectUrl'):
  value=spec.find('.//{*}'+field)
  if value is not None: print(value.text)
 for f in folder.iterdir():
  if f.is_file() and f.name.lower().startswith(('license','notice','thirdparty')):print(f.read_text(errors='replace'))
 print()
