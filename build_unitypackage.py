#!/usr/bin/env python3
"""Build a standard Unity 2022.3 .unitypackage archive from Editor/*.cs, Editor/*.asmdef, README.md, and LICENSE."""
import gzip
import hashlib
import io
import json
import os
import re
import subprocess
import tarfile
import time

ROOT = os.path.dirname(os.path.abspath(__file__))
INSTALL_ROOT = "Assets/UnityAvatarClippingUtility"

FOLDER_META = """fileFormatVersion: 2
guid: {guid}
folderAsset: yes
DefaultImporter:
  externalObjects: {{}}
  userData: 
  assetBundleName: 
  assetBundleVariant: 
"""

CS_META = """fileFormatVersion: 2
guid: {guid}
MonoImporter:
  externalObjects: {{}}
  serializedVersion: 2
  defaultReferences: []
  executionOrder: 0
  icon: {{instanceID: 0}}
  userData: 
  assetBundleName: 
  assetBundleVariant: 
"""

ASMDEF_META = """fileFormatVersion: 2
guid: {guid}
AssemblyDefinitionImporter:
  externalObjects: {{}}
  userData: 
  assetBundleName: 
  assetBundleVariant: 
"""

DEFAULT_META = """fileFormatVersion: 2
guid: {guid}
DefaultImporter:
  externalObjects: {{}}
  userData: 
  assetBundleName: 
  assetBundleVariant: 
"""

TEXT_META = """fileFormatVersion: 2
guid: {guid}
TextScriptImporter:
  externalObjects: {{}}
  userData: 
  assetBundleName: 
  assetBundleVariant: 
"""


def make_guid(asset_path: str) -> str:
    return hashlib.md5(("UnityAvatarClippingUtility::" + asset_path).encode("utf-8")).hexdigest()


def add_dir(tar: tarfile.TarFile, name: str, mtime: int) -> None:
    info = tarfile.TarInfo(name=name)
    info.type = tarfile.DIRTYPE
    info.size = 0
    info.mtime = mtime
    info.mode = 0o755
    tar.addfile(info)


def add_bytes(tar: tarfile.TarFile, name: str, data: bytes, mtime: int) -> None:
    info = tarfile.TarInfo(name=name)
    info.size = len(data)
    info.mtime = mtime
    info.mode = 0o644
    tar.addfile(info, io.BytesIO(data))


def sync_version_tag(version: str) -> str:
    try:
        commit = subprocess.check_output(
            ["git", "rev-parse", "--short", "HEAD"], cwd=ROOT, text=True
        ).strip()
    except Exception:
        commit = "dev"
    rig_path = os.path.join(ROOT, "Editor", "CrossingRigSupport.cs")
    if os.path.isfile(rig_path):
        with open(rig_path, "r", encoding="utf-8", newline="") as f:
            txt = f.read()
        txt2 = re.sub(r'internal const string ToolVersion = "[^"]*";', f'internal const string ToolVersion = "{version}";', txt, count=1)
        txt2 = re.sub(r'internal const string ToolCommit = "[^"]*";', f'internal const string ToolCommit = "{commit}";', txt2, count=1)
        if txt2 != txt:
            with open(rig_path, "w", encoding="utf-8", newline="") as f:
                f.write(txt2)
    return commit


def build_package() -> str:
    with open(os.path.join(ROOT, "package.json"), "r", encoding="utf-8") as f:
        version = json.load(f).get("version", "1.0.0")
    commit = sync_version_tag(version)
    print(f"Stamped CrossingRigSupport: v{version} ({commit})")
    out_path = os.path.join(ROOT, f"UnityAvatarClippingUtility-v{version}.unitypackage")
    tmp_path = out_path + ".tmp"
    try:
        now = int(subprocess.check_output(["git", "log", "-1", "--format=%ct"], cwd=ROOT, text=True).strip())
    except Exception:
        now = int(time.time())

    # Unity 2022.3's Windows .unitypackage importer extracts the gzip layer via 7z.exe using the
    # GZIP FNAME header and expects classic GNU tar ('archtemp.tar', NO PAX extended headers)
    # with explicit <guid> directory entries before asset / asset.meta / pathname.
    try:
        with open(tmp_path, "wb") as raw_f:
            with gzip.GzipFile(filename="archtemp.tar", mode="wb", fileobj=raw_f, mtime=now) as gz:
                with tarfile.open(fileobj=gz, mode="w", format=tarfile.GNU_FORMAT) as tar:
                    # Folder entries
                    for folder in (INSTALL_ROOT, f"{INSTALL_ROOT}/Editor"):
                        guid = make_guid(folder)
                        add_dir(tar, guid, now)
                        add_bytes(tar, f"{guid}/asset.meta", FOLDER_META.format(guid=guid).encode("utf-8"), now)
                        add_bytes(tar, f"{guid}/pathname", folder.encode("utf-8"), now)

                    # Editor C# scripts and .asmdef
                    editor_dir = os.path.join(ROOT, "Editor")
                    for fname in sorted(os.listdir(editor_dir)):
                        if not (fname.endswith(".cs") or fname.endswith(".asmdef")):
                            continue
                        src = os.path.join(editor_dir, fname)
                        if not os.path.isfile(src):
                            continue
                        asset_path = f"{INSTALL_ROOT}/Editor/{fname}"
                        guid = make_guid(asset_path)
                        with open(src, "rb") as f:
                            raw = f.read()
                        meta_tpl = ASMDEF_META if fname.endswith(".asmdef") else CS_META
                        add_dir(tar, guid, now)
                        add_bytes(tar, f"{guid}/asset", raw, now)
                        add_bytes(tar, f"{guid}/asset.meta", meta_tpl.format(guid=guid).encode("utf-8"), now)
                        add_bytes(tar, f"{guid}/pathname", asset_path.encode("utf-8"), now)

                    # README.md & LICENSE
                    for doc_name in ("README.md", "LICENSE"):
                        doc_src = os.path.join(ROOT, doc_name)
                        if not os.path.isfile(doc_src):
                            continue
                        asset_path = f"{INSTALL_ROOT}/{doc_name}"
                        guid = make_guid(asset_path)
                        with open(doc_src, "rb") as f:
                            raw = f.read()
                        doc_meta = TEXT_META if doc_name.endswith(".md") else DEFAULT_META
                        add_dir(tar, guid, now)
                        add_bytes(tar, f"{guid}/asset", raw, now)
                        add_bytes(tar, f"{guid}/asset.meta", doc_meta.format(guid=guid).encode("utf-8"), now)
                        add_bytes(tar, f"{guid}/pathname", asset_path.encode("utf-8"), now)

        os.replace(tmp_path, out_path)
    except Exception:
        if os.path.exists(tmp_path):
            os.remove(tmp_path)
        raise
    return out_path


if __name__ == "__main__":
    pkg = build_package()
    print(f"Built: {pkg} ({os.path.getsize(pkg):,} bytes)")
