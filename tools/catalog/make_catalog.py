"""Keeps catalog/ and PLUGINS.md up to date with every Ireground VST3 plugin.

  python make_catalog.py plan     -> works out which plugins are new/changed (writes catalog/todo.json)
  python make_catalog.py shoot    -> downloads the changed plugins and screenshots them with PluginShot
  python make_catalog.py render   -> writes catalog/plugins.json and PLUGINS.md

Runs on GitHub Actions (Windows). Needs GH_TOKEN for the API.
"""
import base64, io, json, os, re, subprocess, sys, urllib.request, zipfile
from pathlib import Path

OWNER = "Ireground"
ROOT = Path(__file__).resolve().parents[2]
CAT = ROOT / "catalog"
SHOTS = CAT / "shots"
DATA = CAT / "plugins.json"
TODO = CAT / "todo.json"
APPS_FILE = CAT / "apps.json"
# the Windows apps on AppHub: repo -> file to read the version from when the release tag isn't a number
APPS = {"SharedFolder": None, "BounceDraw": None, "PuppetMoves": None, "MotionTracker": None, "TrimCrop": None, "NiceMoves": None, "PluginUpdater": None, "Versecut": None, "BlendIn": None, "WhatYouHear": None,
        "Cubby": "src/Cubby/Cubby.csproj"}
RAW = f"https://raw.githubusercontent.com/{OWNER}/PluginUpdater/main/catalog/shots/"


def api(path):
    req = urllib.request.Request("https://api.github.com" + path, headers={
        "Accept": "application/vnd.github+json", "User-Agent": "plugin-catalog",
        **({"Authorization": "Bearer " + os.environ["GH_TOKEN"]} if os.environ.get("GH_TOKEN") else {})})
    try:
        with urllib.request.urlopen(req, timeout=60) as r:
            return json.load(r)
    except urllib.error.HTTPError as e:
        if e.code == 404:
            return None
        raise


def download(url, dest):
    req = urllib.request.Request(url, headers={"User-Agent": "plugin-catalog", "Accept": "application/octet-stream"})
    with urllib.request.urlopen(req, timeout=300) as r, open(dest, "wb") as f:
        f.write(r.read())


def slug(name):
    return re.sub(r"[^A-Za-z0-9]+", "-", name).strip("-")


def first_paragraph(md):
    parts = re.split(r"\n\s*\n", md or "")
    for idx, p in enumerate(parts):
        p = p.strip()
        if not p or p[0] in "#![`|-*><":
            continue
        if p.endswith(":") and idx + 1 < len(parts):
            # "It does this:" followed by a bullet list -> fold the bullets in
            bullets = [re.sub(r"^[-*]\s+", "", l.strip()) for l in parts[idx + 1].splitlines() if re.match(r"^\s*[-*]\s+", l)]
            if bullets:
                heads = [b.split(":")[0].rstrip(".;") for b in bullets[:3]]
                p = p[:-1] + " " + ", ".join(heads) + "."
        p = re.sub(r"\s*\n\s*", " ", p)
        p = re.sub(r"\*\*(.+?)\*\*", r"\1", p)
        p = re.sub(r"`(.+?)`", r"\1", p)
        p = re.sub(r"(?<!\w)\*(\S.*?)\*(?!\w)", r"\1", p)
        p = re.sub(r"\[(.+?)\]\(.+?\)", r"\1", p)
        return p.rstrip(":")
    return ""


def kind_of(cmake):
    c = cmake or ""
    if re.search(r"IS_MIDI_EFFECT\s+TRUE", c) or (re.search(r"NEEDS_MIDI_OUTPUT\s+TRUE", c) and not re.search(r"IS_SYNTH\s+TRUE", c)):
        return "MIDI tool"
    if re.search(r"IS_SYNTH\s+TRUE", c):
        return "Instrument"
    return "Effect"


def text_file(repo, path):
    d = api(f"/repos/{OWNER}/{repo}/contents/{path}")
    if not d or "content" not in d:
        return ""
    return base64.b64decode(d["content"]).decode("utf-8", "replace")


def current():
    """Every repo whose latest release has a -VST3.zip."""
    repos = []
    page = 1
    while True:
        batch = api(f"/users/{OWNER}/repos?per_page=100&type=owner&page={page}") or []
        repos += [r for r in batch if not r.get("archived")]
        if len(batch) < 100:
            break
        page += 1
    out = []
    for r in sorted(repos, key=lambda r: r["name"].lower()):
        rel = api(f"/repos/{OWNER}/{r['name']}/releases/latest")
        if not rel:
            continue
        zips = [a for a in rel.get("assets", []) if a["name"].endswith("-VST3.zip")]
        if not zips:
            continue
        body = rel.get("body") or ""
        m = re.search(r"^Bundles:\s*(.+)$", body, re.M)
        bundles = [b.strip() for b in m.group(1).split(";")] if m else []
        changes = []
        for line in body.splitlines():
            if " | " in line and re.match(r"^\d{4}-", line):
                d, t = line.split(" | ", 1)
                if not t.startswith("Publish each build as a 'latest' release"):
                    changes.append({"date": d.strip(), "text": t.strip()})
        out.append({
            "repo": r["name"], "release_id": rel["id"], "published": rel.get("published_at"),
            "zip": zips[0]["browser_download_url"], "bundles": bundles, "changes": changes[:5],
            "repo_desc": r.get("description") or "",
        })
    return out


def version_of(cmake):
    m = re.search(r"^\s*project\s*\([^)]*?VERSION\s+([0-9][0-9.]*)", cmake or "", re.M)
    return m.group(1) if m else ""


def apps():
    """Version and date of each Windows app's latest release."""
    out = {}
    for repo, path in APPS.items():
        rel = api(f"/repos/{OWNER}/{repo}/releases/latest")
        if not rel:
            continue
        m = re.fullmatch(r"v?(\d[\d.]*)", rel.get("tag_name") or "")
        if not m and path:
            m = re.search(r"<Version>([\d.]+)", text_file(repo, path))
        out[repo] = {"version": m.group(1) if m else "", "updated": rel.get("published_at")}
    return out


def plan():
    CAT.mkdir(exist_ok=True)
    old = {p["repo"]: p for p in json.loads(DATA.read_text("utf-8"))} if DATA.exists() else {}
    cur = current()
    force = os.environ.get("FORCE") == "true"
    todo = [p for p in cur if force or p["repo"] not in old or old[p["repo"]].get("release_id") != p["release_id"]
            or not all((SHOTS / s).exists() for s in old[p["repo"]].get("shots", []))]
    removed = [r for r in old if r not in {p["repo"] for p in cur}]
    TODO.write_text(json.dumps({"current": cur, "todo": [p["repo"] for p in todo], "removed": removed}, indent=1), "utf-8")
    now = apps()
    apps_changed = not APPS_FILE.exists() or json.loads(APPS_FILE.read_text("utf-8")) != now
    APPS_FILE.write_text(json.dumps(now, indent=1), "utf-8")
    changed = bool(todo or removed) or apps_changed or any("version" not in p for p in old.values())
    print(f"{len(cur)} plugins, {len(todo)} new/changed, {len(removed)} removed")
    if os.environ.get("GITHUB_OUTPUT"):
        with open(os.environ["GITHUB_OUTPUT"], "a") as f:
            f.write(f"changed={'true' if changed else 'false'}\n")


def shoot():
    t = json.loads(TODO.read_text("utf-8"))
    exe = next(ROOT.glob("shotbuild/**/PluginShot.exe"))
    work = ROOT / "work"
    SHOTS.mkdir(parents=True, exist_ok=True)
    for p in t["current"]:
        if p["repo"] not in t["todo"]:
            continue
        z = work / (p["repo"] + ".zip")
        z.parent.mkdir(exist_ok=True)
        download(p["zip"], z)
        ex = work / p["repo"]
        zipfile.ZipFile(z).extractall(ex)
        for b in sorted(ex.glob("*.vst3")):
            out = SHOTS / (slug(b.stem) + ".png")
            print("===", b.name, flush=True)
            try:
                subprocess.run([str(exe), str(out), str(b)], timeout=90)
            except subprocess.TimeoutExpired:
                print("timed out")


def render():
    t = json.loads(TODO.read_text("utf-8"))
    old = {p["repo"]: p for p in json.loads(DATA.read_text("utf-8"))} if DATA.exists() else {}
    items = []
    for p in t["current"]:
        o = old.get(p["repo"], {})
        if p["repo"] in t["todo"] or not o.get("desc") or "version" not in o:
            readme = text_file(p["repo"], "README.md")
            desc = first_paragraph(readme) or p["repo_desc"]
            cmake = text_file(p["repo"], "CMakeLists.txt")
            kind, version = kind_of(cmake), version_of(cmake)
            first_seen = o.get("first_seen") or p["published"]
        else:
            version = o["version"]
            desc, kind, first_seen = o["desc"], o["kind"], o.get("first_seen") or p["published"]
        bundles = p["bundles"] or [p["repo"] + ".vst3"]
        names = [b[:-5] if b.endswith(".vst3") else b for b in bundles]
        names.sort(key=lambda n: (0 if n.lower() == p["repo"].lower() else 1, n.lower()))
        shots = [slug(n) + ".png" for n in names if (SHOTS / (slug(n) + ".png")).exists()]
        items.append({
            "repo": p["repo"], "name": " + ".join(names), "names": names, "kind": kind, "version": version, "desc": desc,
            "release_id": p["release_id"], "updated": p["published"], "first_seen": first_seen,
            "changes": p["changes"], "shots": shots,
            "url": f"https://github.com/{OWNER}/{p['repo']}",
            "download": p["zip"],
        })
    for r in t["removed"]:
        for n in old[r].get("shots", []):
            (SHOTS / n).unlink(missing_ok=True)
    items.sort(key=lambda i: i["name"].lower())
    DATA.write_text(json.dumps(items, indent=1, ensure_ascii=False), "utf-8")
    TODO.unlink(missing_ok=True)

    order = ["Instrument", "Effect", "MIDI tool"]
    titles = {"Instrument": "Instruments", "Effect": "Effects", "MIDI tool": "MIDI tools"}
    md = ["# My plugins", "",
          f"All {len(items)} VST3 plugins, updated automatically when a new plugin or build appears. "
          "Install or update them with **PluginUpdater**.", ""]
    for k in order:
        group = [i for i in items if i["kind"] == k]
        if not group:
            continue
        md += [f"## {titles[k]} ({len(group)})", ""]
        for i in group:
            md += [f"### {i['name']}" + (f" {i['version']}" if i['version'] else ""), "", i["desc"], ""]
            for s in i["shots"]:
                md += [f'<img src="catalog/shots/{s}" alt="{i["name"]}" width="640">', ""]
            if not i["shots"]:
                md += ["*(no screenshot yet)*", ""]
            md += [f"[Repo]({i['url']}) · [Download]({i['download']}) · last build {i['updated'][:10] if i['updated'] else '—'}", ""]
    (ROOT / "PLUGINS.md").write_text("\n".join(md), "utf-8")
    print(f"wrote {len(items)} plugins")


if __name__ == "__main__":
    {"plan": plan, "shoot": shoot, "render": render}[sys.argv[1]]()
