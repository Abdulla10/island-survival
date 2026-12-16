#!/usr/bin/env python3
"""
Resolves, on the CI machine (which has normal internet access):
  1. the newest Unity 6 LTS editor version that has an official GameCI iOS Docker image,
  2. the newest released version of each Unity package compatible with that editor,
  3. the licensed Arabic UI font (Tajawal, SIL Open Font License).
Writes unity/ProjectSettings/ProjectVersion.txt and unity/Packages/manifest.json,
and prints the editor version for the next workflow steps.
"""
import json, os, re, sys, urllib.request

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
UNITY = os.path.join(ROOT, "unity")
LTS_MINORS = [int(x) for x in os.environ.get("UNITY_LTS_MINORS", "7,3,0").split(",")]  # Unity 6.x LTS streams, preferred first


def get(url):
    req = urllib.request.Request(url, headers={"User-Agent": "island-survival-ci"})
    with urllib.request.urlopen(req, timeout=60) as r:
        return r.read()


def vkey(v):
    m = re.match(r"(\d+)\.(\d+)\.(\d+)([abfp])(\d+)", v)
    return tuple(int(x) if x.isdigit() else x for x in m.groups()) if m else (0,)


def editor_version():
    forced = os.environ.get("UNITY_VERSION", "").strip()
    if forced:
        return forced
    found = {}
    url = "https://hub.docker.com/v2/repositories/unityci/editor/tags?page_size=100&name=-ios-3"
    pages = 0
    while url and pages < 40:
        data = json.loads(get(url))
        for t in data.get("results", []):
            m = re.match(r"^ubuntu-(6000\.(\d+)\.\d+f\d+)-ios-3", t["name"])
            if m:
                found.setdefault(int(m.group(2)), set()).add(m.group(1))
        url = data.get("next")
        pages += 1
    for minor in LTS_MINORS:
        if minor in found:
            return sorted(found[minor], key=vkey)[-1]
    raise SystemExit("No Unity 6 LTS iOS image found; set UNITY_VERSION explicitly. Found: %s" % found)


def unity_cmp(a, b):
    pa = [int(x) for x in re.findall(r"\d+", a)[:2]]
    pb = [int(x) for x in re.findall(r"\d+", b)[:2]]
    return (pa > pb) - (pa < pb)


def package_version(name, editor):
    meta = json.loads(get("https://packages.unity.com/" + name))
    editor_mm = ".".join(editor.split(".")[:2])
    ok = []
    for v, info in meta["versions"].items():
        if re.search(r"-(pre|exp|preview)", v):
            continue
        need = info.get("unity")
        if need and unity_cmp(need, editor_mm) > 0:
            continue
        ok.append(v)
    if not ok:
        raise SystemExit("No compatible version for " + name)
    return sorted(ok, key=lambda s: [int(x) if x.isdigit() else 0 for x in re.split(r"[.-]", s)])[-1]


def main():
    editor = editor_version()
    with open(os.path.join(UNITY, "ProjectSettings", "ProjectVersion.txt"), "w") as f:
        f.write("m_EditorVersion: %s\n" % editor)

    path = os.path.join(UNITY, "Packages", "manifest.json")
    manifest = json.load(open(path))
    for name, v in list(manifest["dependencies"].items()):
        if v == "AUTO":
            manifest["dependencies"][name] = package_version(name, editor)
    json.dump(manifest, open(path, "w"), indent=2)

    fonts = os.path.join(UNITY, "Assets", "IslandSurvival", "Resources", "Fonts")
    os.makedirs(fonts, exist_ok=True)
    base = "https://raw.githubusercontent.com/google/fonts/main/ofl/tajawal/"
    for f in ["Tajawal-Regular.ttf", "Tajawal-Bold.ttf", "Tajawal-ExtraBold.ttf", "OFL.txt"]:
        data = get(base + f)
        if f.endswith(".ttf") and data[:4] not in (b"\x00\x01\x00\x00", b"OTTO", b"true"):
            raise SystemExit("Font download looks invalid: " + f)
        open(os.path.join(fonts, f if f != "OFL.txt" else "Tajawal-OFL.txt"), "wb").write(data)

    print(json.dumps(manifest["dependencies"], indent=2), file=sys.stderr)
    print(editor)


if __name__ == "__main__":
    main()
