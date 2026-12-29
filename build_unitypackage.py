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
import zipfile

ROOT = os.path.dirname(os.path.abspath(__file__))
INSTALL_ROOT = "Assets/UnityAvatarClippingUtility"
GITHUB_REPO = "FPSLynxxx/UnityAvatarClippingUtility"
VPM_PAGES_BASE = "https://fpslynxxx.github.io/UnityAvatarClippingUtility"
VPM_REPO_URL = f"{VPM_PAGES_BASE}/index.json"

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
                    # Folder entries (including optional Editor subdirectories like Editor/Mcp)
                    editor_dir = os.path.join(ROOT, "Editor")
                    sub_dirs = []
                    editor_files = []
                    for cur_root, dirs, files in os.walk(editor_dir):
                        dirs.sort()
                        rel_dir = os.path.relpath(cur_root, editor_dir).replace("\\", "/")
                        if rel_dir != ".":
                            sub_dirs.append(rel_dir)
                        for fname in sorted(files):
                            if not (fname.endswith(".cs") or fname.endswith(".asmdef")):
                                continue
                            rel_file = fname if rel_dir == "." else f"{rel_dir}/{fname}"
                            editor_files.append((os.path.join(cur_root, fname), rel_file))

                    folders = [INSTALL_ROOT, f"{INSTALL_ROOT}/Editor"] + [f"{INSTALL_ROOT}/Editor/{d}" for d in sub_dirs]
                    for folder in folders:
                        guid = make_guid(folder)
                        add_dir(tar, guid, now)
                        add_bytes(tar, f"{guid}/asset.meta", FOLDER_META.format(guid=guid).encode("utf-8"), now)
                        add_bytes(tar, f"{guid}/pathname", folder.encode("utf-8"), now)

                    # Editor C# scripts and .asmdef (root + optional subdirs)
                    for src, rel_file in editor_files:
                        asset_path = f"{INSTALL_ROOT}/Editor/{rel_file}"
                        guid = make_guid(asset_path)
                        with open(src, "rb") as f:
                            raw = f.read()
                        meta_tpl = ASMDEF_META if rel_file.endswith(".asmdef") else CS_META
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


def build_vpm_zip_and_listing(now: int) -> tuple[str, str, str]:
    pkg_json_path = os.path.join(ROOT, "package.json")
    with open(pkg_json_path, "r", encoding="utf-8") as f:
        pkg_meta = json.load(f)
    pkg_name = pkg_meta["name"]
    version = pkg_meta["version"]
    zip_filename = f"{pkg_name}-{version}.zip"
    zip_path = os.path.join(ROOT, zip_filename)
    tmp_zip = zip_path + ".tmp"
    zip_url = f"https://github.com/{GITHUB_REPO}/releases/download/v{version}/{zip_filename}"

    # Deterministic zip timestamp (>= 1980-01-01 required by ZIP spec)
    dt = time.gmtime(max(now, 315532800))
    zip_time = (dt.tm_year, dt.tm_mon, dt.tm_mday, dt.tm_hour, dt.tm_min, dt.tm_sec)

    def write_zip_bytes(zf: zipfile.ZipFile, arcname: str, data: bytes) -> None:
        zi = zipfile.ZipInfo(filename=arcname, date_time=zip_time)
        zi.compress_type = zipfile.ZIP_DEFLATED
        zi.external_attr = 0o100644 << 16
        zf.writestr(zi, data)

    # Embed release URL in package.json inside the VPM archive
    pkg_inside = dict(pkg_meta)
    pkg_inside["url"] = zip_url
    pkg_bytes = (json.dumps(pkg_inside, indent=2) + "\n").encode("utf-8")

    try:
        with zipfile.ZipFile(tmp_zip, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=9) as zf:
            write_zip_bytes(zf, "package.json", pkg_bytes)
            write_zip_bytes(zf, "package.json.meta", TEXT_META.format(guid=make_guid("VPM::package.json")).encode("utf-8"))
            write_zip_bytes(zf, "Editor.meta", FOLDER_META.format(guid=make_guid(f"{INSTALL_ROOT}/Editor")).encode("utf-8"))

            editor_dir = os.path.join(ROOT, "Editor")
            for cur_root, dirs, files in os.walk(editor_dir):
                dirs.sort()
                rel_dir = os.path.relpath(cur_root, editor_dir).replace("\\", "/")
                if rel_dir != ".":
                    write_zip_bytes(zf, f"Editor/{rel_dir}.meta", FOLDER_META.format(guid=make_guid(f"{INSTALL_ROOT}/Editor/{rel_dir}")).encode("utf-8"))
                for fname in sorted(files):
                    if not (fname.endswith(".cs") or fname.endswith(".asmdef")):
                        continue
                    src = os.path.join(cur_root, fname)
                    if not os.path.isfile(src):
                        continue
                    rel_file = fname if rel_dir == "." else f"{rel_dir}/{fname}"
                    with open(src, "rb") as f:
                        raw = f.read()
                    guid = make_guid(f"{INSTALL_ROOT}/Editor/{rel_file}")
                    meta_tpl = ASMDEF_META if fname.endswith(".asmdef") else CS_META
                    write_zip_bytes(zf, f"Editor/{rel_file}", raw)
                    write_zip_bytes(zf, f"Editor/{rel_file}.meta", meta_tpl.format(guid=guid).encode("utf-8"))

            for doc_name in ("README.md", "LICENSE"):
                doc_src = os.path.join(ROOT, doc_name)
                if not os.path.isfile(doc_src):
                    continue
                with open(doc_src, "rb") as f:
                    raw = f.read()
                guid = make_guid(f"{INSTALL_ROOT}/{doc_name}")
                doc_meta = TEXT_META if doc_name.endswith(".md") else DEFAULT_META
                write_zip_bytes(zf, doc_name, raw)
                write_zip_bytes(zf, f"{doc_name}.meta", doc_meta.format(guid=guid).encode("utf-8"))

        os.replace(tmp_zip, zip_path)
    except Exception:
        if os.path.exists(tmp_zip):
            os.remove(tmp_zip)
        raise

    with open(zip_path, "rb") as f:
        sha256_hex = hashlib.sha256(f.read()).hexdigest()

    # Build/update docs/index.json (official VPM repository listing)
    docs_dir = os.path.join(ROOT, "docs")
    os.makedirs(docs_dir, exist_ok=True)
    index_json_path = os.path.join(docs_dir, "index.json")
    existing_versions = {}
    if os.path.isfile(index_json_path):
        try:
            with open(index_json_path, "r", encoding="utf-8") as f:
                old = json.load(f)
            existing_versions = old.get("packages", {}).get(pkg_name, {}).get("versions", {})
        except Exception:
            existing_versions = {}

    ver_entry = dict(pkg_meta)
    ver_entry["url"] = zip_url
    ver_entry["zipSHA256"] = sha256_hex
    existing_versions[version] = ver_entry

    repo_manifest = {
        "name": pkg_meta.get("displayName", "Unity Avatar Clipping Utility"),
        "author": pkg_meta.get("author", {}).get("name", "FPSLynxxx"),
        "url": VPM_REPO_URL,
        "id": f"{pkg_name}.vpm",
        "packages": {
            pkg_name: {
                "versions": existing_versions
            }
        }
    }
    with open(index_json_path, "w", encoding="utf-8", newline="\n") as f:
        json.dump(repo_manifest, f, indent=2)
        f.write("\n")

    # Build clean GitHub Pages landing page (docs/index.html) with 1-click Add to VCC / ALCOM
    vcc_link = f"vcc://vpm/addRepo?url={VPM_REPO_URL}"
    rel_url = f"https://github.com/{GITHUB_REPO}/releases/latest"
    index_html_path = os.path.join(docs_dir, "index.html")
    html = f"""<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width,initial-scale=1">
<title>{pkg_meta.get("displayName", "Unity Avatar Clipping Utility")} — VPM Repository</title>
<style>
:root{{--bg:#1B1E23;--surface:#242830;--track:#15181C;--border:#323946;--text:#EDF1F7;--sec:#9BA6B6;--accent:#1F9E89;--accent-hov:#25B59D;--accent-t:#63E2CB;color-scheme:dark}}
*{{box-sizing:border-box}}
body{{margin:0;min-height:100vh;display:grid;place-items:center;padding:24px;background:var(--bg);color:var(--text);font-family:system-ui,-apple-system,'Segoe UI',Roboto,sans-serif;line-height:1.5}}
.card{{max-width:620px;width:100%;background:var(--surface);border:1px solid var(--border);border-radius:10px;padding:26px 28px}}
.top{{display:flex;align-items:center;gap:10px;flex-wrap:wrap;margin-bottom:8px}}
h1{{margin:0;font-size:21px;font-weight:700}}
.pill{{display:inline-block;padding:2px 8px;border-radius:4px;font-size:11.5px;font-weight:600;background:rgba(31,158,137,.16);border:1px solid rgba(31,158,137,.45);color:var(--accent-t)}}
p{{margin:0 0 16px;color:var(--sec);font-size:14px}}
.actions{{display:flex;gap:8px;flex-wrap:wrap;margin-bottom:16px}}
.btn{{display:inline-flex;align-items:center;justify-content:center;height:38px;padding:0 16px;border-radius:6px;font-size:13.5px;font-weight:600;text-decoration:none;cursor:pointer;border:1px solid transparent;font-family:inherit}}
.btn-pri{{background:var(--accent);color:#fff;border-color:var(--accent-hov)}}
.btn-pri:hover{{background:var(--accent-hov)}}
.btn-sec{{background:#2D333E;color:var(--text);border-color:#3F4858}}
.btn-sec:hover{{background:#373F4D}}
.url-box{{display:flex;gap:8px;align-items:center;background:var(--track);border:1px solid var(--border);border-radius:6px;padding:8px 10px;margin-bottom:14px}}
code{{flex:1;font-size:12px;color:var(--text);overflow-x:auto;white-space:nowrap;font-family:ui-monospace,SFMono-Regular,Consolas,monospace}}
.foot{{font-size:12px;color:var(--sec)}}
.foot a{{color:var(--accent-t);text-decoration:none}}
.foot a:hover{{text-decoration:underline}}
</style>
</head>
<body>
<main class="card">
  <div class="top">
    <h1>Unity Avatar Clipping Utility</h1>
    <span class="pill">v{version}</span>
  </div>
  <p>Nondestructive VRChat SDK3 avatar clipping scanner &amp; Scene View review workbench for Unity 2022.3. Add this VPM repository to VCC or ALCOM for 1-click installs and automatic updates.</p>
  <div class="actions">
    <a class="btn btn-pri" href="{vcc_link}">Add to VCC / ALCOM</a>
    <a class="btn btn-sec" href="{rel_url}">Download .unitypackage</a>
    <a class="btn btn-sec" href="https://github.com/{GITHUB_REPO}">GitHub Repo</a>
  </div>
  <div class="url-box">
    <code id="repoUrl">{VPM_REPO_URL}</code>
    <button type="button" class="btn btn-sec" style="height:28px;padding:0 10px;font-size:12px" onclick="navigator.clipboard.writeText('{VPM_REPO_URL}');this.textContent='Copied!';setTimeout(()=>this.textContent='Copy URL',1400)">Copy URL</button>
  </div>
  <div class="foot">Package ID: <code>{pkg_name}</code> · License: MIT · <a href="index.json">index.json</a></div>
</main>
</body>
</html>
"""
    with open(index_html_path, "w", encoding="utf-8", newline="\n") as f:
        f.write(html)
    return zip_path, sha256_hex, index_json_path


if __name__ == "__main__":
    pkg = build_package()
    try:
        now_ts = int(subprocess.check_output(["git", "log", "-1", "--format=%ct"], cwd=ROOT, text=True).strip())
    except Exception:
        now_ts = int(time.time())
    vpm_zip, sha, idx_json = build_vpm_zip_and_listing(now_ts)
    print(f"Built .unitypackage: {pkg} ({os.path.getsize(pkg):,} bytes)")
    print(f"Built VPM zip:       {vpm_zip} ({os.path.getsize(vpm_zip):,} bytes, sha256={sha[:16]}...)")
    print(f"Updated VPM listing: {idx_json}")
