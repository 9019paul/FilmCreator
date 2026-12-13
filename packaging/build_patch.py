"""Package only the application update. The installed runtime and tools are reused."""
import hashlib
import json
import os
from pathlib import Path
import shutil
import sys
import zipfile

source, release, destination = (Path(arg).resolve() for arg in sys.argv[1:])
here = Path(__file__).resolve().parent
stage = destination.parent / "build-temp" / "update-package"
payload = stage / "payload"
payload.mkdir(parents=True, exist_ok=True)

def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest().upper()

files = []
for name in ("FilmCreator.exe", "FilmCreator.dll", "FilmCreator.Core.dll",
             "FilmCreator.deps.json", "FilmCreator.runtimeconfig.json", "FilmCreator.pdb", "FilmCreator.Core.pdb"):
    shutil.copy2(release / name, payload / name)
    files.append({"name": name, "sha256": digest(payload / name)})
tools = [{"name": "tools/" + name, "sha256": digest(source / "tools" / name)}
         for name in ("ffmpeg.exe", "filmcreator-ultra-key.exe")]
manifest = {"release": digest(payload / "FilmCreator.dll")[:12], "files": files,
            "baseApp": digest(source / "FilmCreator.dll"), "baseCore": digest(source / "FilmCreator.Core.dll"),
            "tools": tools}
(stage / "patch.json").write_text(json.dumps(manifest, indent=2), encoding="utf-8")
for name in ("Apply-Patch.cmd", "Install-Patch.ps1"):
    (stage / name).write_bytes((here / name).read_text(encoding="utf-8").replace("\n", "\r\n").encode("ascii"))
(stage / "사용법.txt").write_text(
    "FilmCreator 0.2.0 → 0.3.0 패치\n\n"
    "1. ZIP 전체를 폴더에 풀고 FilmCreator를 닫으세요.\n"
    "2. Apply-Patch.cmd를 두 번 클릭하세요.\n"
    "3. FilmCreator 0.3 is ready가 뜨면 기존 바탕화면 FilmCreator로 실행하세요.\n"
    "4. 아래 정밀 편집을 펼쳐 영상 겹치기나 대사 분리를 선택하세요.\n\n"
    "바탕화면에 기존 FilmCreator 바로가기가 있어야 합니다. 실패할 경우 표시된 오류를 확인하세요.\n"
    "기존 설치는 보존됩니다. 되돌아가려면 설치 창에 표시한 FilmCreator-0.2.lnk를 사용하세요.\n"
    "0.3에서 저장한 작품은 0.2가 열 수 없습니다. 예전 작품은 다른 이름으로 저장하세요.\n",
    encoding="utf-8-sig")
with zipfile.ZipFile(destination, "w", compression=zipfile.ZIP_DEFLATED) as archive:
    for path in sorted(stage.rglob("*")):
        if path.is_file():
            archive.write(path, path.relative_to(stage))
with zipfile.ZipFile(destination) as archive:
    assert archive.testzip() is None
print(destination, destination.stat().st_size)
