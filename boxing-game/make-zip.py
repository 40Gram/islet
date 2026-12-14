# Zips the packaged Windows build: release/TitleShot-Windows.zip (folder TitleShot/ with TitleShot.exe + instructions).
import os, zipfile
src = 'release/TitleShot-win32-x64'
txt = open('electron/КАК ЗАПУСТИТЬ.txt', encoding='utf-8').read()
with zipfile.ZipFile('release/TitleShot-Windows.zip', 'w', zipfile.ZIP_DEFLATED, compresslevel=6) as z:
    for root, dirs, files in os.walk(src):
        for f in files:
            full = os.path.join(root, f)
            z.write(full, os.path.join('TitleShot', os.path.relpath(full, src)))
    z.writestr('TitleShot/КАК ЗАПУСТИТЬ.txt', txt.replace('\n', '\r\n').encode('utf-8-sig'))
print('ok', os.path.getsize('release/TitleShot-Windows.zip') // 1048576, 'MB')
