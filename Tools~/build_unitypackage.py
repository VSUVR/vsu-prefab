import gzip
import io
import json
import os
import re
import sys
import tarfile
import time

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
FILE_PREFIX = "vsu-prefab"


def skipped(name):
    return name.startswith(".") or name.endswith("~")


def main():
    with open(os.path.join(ROOT, "package.json"), encoding="utf-8") as f:
        pkg = json.load(f)
    prefix = "Packages/" + pkg["name"]
    entries = []
    missing = []
    for dirpath, dirnames, filenames in os.walk(ROOT):
        dirnames[:] = sorted(d for d in dirnames if not skipped(d))
        for name in sorted(dirnames) + sorted(f for f in filenames if not f.endswith(".meta") and not skipped(f)):
            path = os.path.join(dirpath, name)
            meta = path + ".meta"
            if not os.path.isfile(meta):
                missing.append(os.path.relpath(path, ROOT))
                continue
            with open(meta, encoding="utf-8") as f:
                guid = re.search(r"^guid: ([0-9a-f]{32})", f.read(), re.M).group(1)
            rel = os.path.relpath(path, ROOT).replace("\\", "/")
            entries.append((guid, prefix + "/" + rel, path, meta, os.path.isdir(path)))
    if missing:
        sys.exit("Missing .meta files (open the package in Unity once):\n  " + "\n  ".join(missing))

    out_dir = os.path.join(ROOT, "Releases~")
    os.makedirs(out_dir, exist_ok=True)
    out = os.path.join(out_dir, f"{FILE_PREFIX}-{pkg['version']}.unitypackage")
    raw = io.BytesIO()
    built = int(time.time())
    with tarfile.open(fileobj=raw, mode="w", format=tarfile.GNU_FORMAT) as tar:
        def add_bytes(name, data):
            info = tarfile.TarInfo(name)
            info.size = len(data)
            info.mtime = built
            info.mode = 0o644
            tar.addfile(info, io.BytesIO(data))

        for guid, pathname, path, meta, is_dir in sorted(entries):
            dir_info = tarfile.TarInfo(guid)
            dir_info.type = tarfile.DIRTYPE
            dir_info.mode = 0o755
            tar.addfile(dir_info)
            add_bytes(guid + "/pathname", pathname.encode("utf-8"))
            with open(meta, "rb") as f:
                add_bytes(guid + "/asset.meta", f.read())
            if not is_dir:
                with open(path, "rb") as f:
                    add_bytes(guid + "/asset", f.read())
    with open(out, "wb") as f:
        with gzip.GzipFile(filename="", mode="wb", fileobj=f, mtime=0) as gz:
            gz.write(raw.getvalue())
    print(f"{out} ({len(entries)} entries)")


if __name__ == "__main__":
    main()
