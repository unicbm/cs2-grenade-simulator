"""Package a win-x64 self-contained publish directory. Run from the repository root."""
import io
import json
import sys
import xml.etree.ElementTree as ET
from pathlib import Path
from zipfile import ZipFile, ZIP_DEFLATED

runtime, output = map(Path, sys.argv[1:])
deps = json.loads((Path('src/Cs2Grenades/bin/Release/net10.0/win-x64/Cs2Grenades.deps.json')).read_text(encoding='utf-8-sig'))
assets = json.loads(Path('src/Cs2Grenades/obj/project.assets.json').read_text(encoding='utf-8-sig'))
roots = list(map(Path, assets['packageFolders']))
source = io.BytesIO()
names = [str(file) for directory in ('src/Cs2Grenades', 'src/Geometry', 'viewer', 'tests')
         for file in sorted(Path(directory).iterdir())
         if file.is_file() and (file.suffix in {'.cs', '.csproj', '.js', '.css', '.html'}
                                or file.name in {'VRF-LICENSE', '.gitignore', 'bootstrap.ps1', 'vrf.patch'})]
with ZipFile(source,'w',ZIP_DEFLATED) as archive:
    for name in names + ['LICENSE','API.md','README.md','README.zh-CN.md','.gitignore','.gitattributes',
                         'START-HERE.txt','package.py']:
        if set(Path(name).parts) & {'.vrf','bin','obj'}:
            raise ValueError(name)
        archive.write(name)
mit = Path('src/Geometry/VRF-LICENSE').read_text().split('Permission is hereby')[1]
bsd = """Redistribution and use in source and binary forms, with or without modification, are permitted provided that the following conditions are met:
1. Redistributions of source code must retain the above copyright notice, this list of conditions and the following disclaimer.
2. Redistributions in binary form must reproduce the above copyright notice, this list of conditions and the following disclaimer in the documentation and/or other materials provided with the distribution.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE."""
with ZipFile(output,'w',ZIP_DEFLATED) as archive:
    for file in ('START-HERE.txt','LICENSE'):
        archive.write(file)
    archive.writestr('source.zip',source.getvalue())
    archive.write('src/Geometry/VRF-LICENSE','licenses/VRF-LICENSE')
    archive.write(runtime/'Cs2Grenades.exe','Cs2Grenades.exe')
    for key, lib in deps['libraries'].items():
        if lib['type']=='project':
            continue
        package = key.removeprefix('runtimepack.').lower()
        folder = next(root/package for root in roots if (root/package).is_dir())
        metadata = ET.parse(next(folder.glob('*.nuspec'))).find('{*}metadata')
        prefix = 'licenses/'+package.replace('/','-')+'/'
        for file in folder.iterdir():
            if file.name.lower() in ('license.txt','copying','third-party-notices.txt','license'):
                archive.write(file,prefix+file.name)
        license_id = metadata.findtext('{*}license') or ('MIT' if key.startswith('K4os.Compression.LZ4/') else None)
        if license_id == 'COPYING':
            continue
        if license_id not in ('MIT','BSD-2-Clause'):
            raise ValueError(key)
        owner = metadata.findtext('{*}copyright') or metadata.findtext('{*}authors')
        text = bsd if license_id=='BSD-2-Clause' else 'Permission is hereby'+mit
        archive.writestr(prefix+'NOTICE.txt',f'{key} ({license_id})\nCopyright: {owner}\n\n{text}')
print(output, output.stat().st_size)
