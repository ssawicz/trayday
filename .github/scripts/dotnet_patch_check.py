"""Sprawdza, czy po ostatnim wydaniu TrayDay wyszła łatka bezpieczeństwa runtime .NET (SEC-30).

Instalator zawiera runtime .NET z SDK przypiętego w global.json, więc poprawka bezpieczeństwa .NET trafia do
użytkowników dopiero z nowym wydaniem TrayDay. Skrypt porównuje runtime z SDK z global.json w tagu ostatniego
wydania z oficjalnymi metadanymi wydań .NET i zakłada zgłoszenie (issue), gdy po nim wyszła łatka bezpieczeństwa
albo gdy kanał .NET przestał być wspierany. Nie zakłada drugiego zgłoszenia o tym samym tytule.

Uruchamiany przez .github/workflows/kontrola-dotnet.yml. Lokalnie: python dotnet_patch_check.py --dry-run
(wymaga gh zalogowanego do repozytorium; zamiast zakładać zgłoszenie wypisuje jego treść).
"""
import argparse
import base64
import json
import os
import re
import subprocess
import sys
import urllib.request

METADATA = "https://builds.dotnet.microsoft.com/dotnet/release-metadata/{channel}/releases.json"
VERSION_RX = re.compile(r"^\d+(\.\d+){1,3}$")
CVE_RX = re.compile(r"^CVE-\d{4}-\d{4,7}$")


def gh(*args):
    return subprocess.run(["gh", *args], check=True, capture_output=True, text=True).stdout


def version(s):
    return tuple(int(p) for p in s.split("."))


def released_sdk(repo):
    """Tag ostatniego wydania i wersja SDK z global.json w tym tagu."""
    tag = gh("api", f"repos/{repo}/releases/latest", "--jq", ".tag_name").strip()
    if not re.fullmatch(r"v\d+(\.\d+){1,3}", tag):
        raise SystemExit(f"Nieoczekiwany tag ostatniego wydania: {tag!r}")
    content = gh("api", f"repos/{repo}/contents/global.json?ref={tag}", "--jq", ".content")
    sdk = json.loads(base64.b64decode(content))["sdk"]["version"]
    if not VERSION_RX.match(sdk):
        raise SystemExit(f"Nieoczekiwana wersja SDK w global.json ({tag}): {sdk!r}")
    return tag, sdk


def load_metadata(channel):
    req = urllib.request.Request(METADATA.format(channel=channel), headers={"User-Agent": "TrayDay-dotnet-check"})
    with urllib.request.urlopen(req, timeout=60) as r:
        return json.load(r)


def find_findings(meta, sdk):
    """(runtime z SDK, lista nowszych wydań z łatkami bezpieczeństwa, czy kanał bez wsparcia)."""
    releases = [r for r in meta.get("releases", []) if VERSION_RX.match(r.get("release-version", ""))]
    base = None
    for r in releases:
        sdks = [s.get("version") for s in r.get("sdks") or []] + [(r.get("sdk") or {}).get("version")]
        if sdk in sdks:
            base = r
            break
    if base is None:
        raise SystemExit(f"Nie znaleziono SDK {sdk} w metadanych .NET {meta.get('channel-version')}")
    base_v = version(base["release-version"])
    newer = sorted((r for r in releases if version(r["release-version"]) > base_v and r.get("security")),
                   key=lambda r: version(r["release-version"]))
    eol = meta.get("support-phase") == "eol"
    return base["runtime"]["version"], newer, eol


def issue_text(tag, sdk, runtime, newer, meta):
    latest_sdk = meta.get("latest-sdk", "?")
    latest_runtime = meta.get("latest-runtime", "?")
    if newer:
        title = f"Łatka bezpieczeństwa .NET {latest_runtime}: wydaj wersję poprawkową"
    else:
        title = f".NET {meta.get('channel-version')} bez wsparcia: przenieś program na nowszy .NET"
    lines = [
        f"Ostatnie wydanie {tag} zawiera runtime .NET {runtime} (SDK {sdk} z `global.json`).",
        "",
    ]
    if newer:
        lines.append("Po nim wyszły wydania .NET z poprawkami bezpieczeństwa:")
        for r in newer:
            cves = sorted({c.get("cve-id", "") for c in r.get("cve-list") or [] if CVE_RX.match(c.get("cve-id", ""))})
            lines.append(f"- {r['release-version']} ({r.get('release-date', '?')}): " + (", ".join(cves) if cves else "bez listy CVE"))
        lines += [
            "",
            "Co zrobić:",
            f"1. W `global.json` ustaw SDK {latest_sdk} (runtime {latest_runtime}); Dependabot może już mieć taki PR.",
            "2. Podnieś `<Version>` i dopisz sekcję w `CHANGELOG.md` (np. „Aktualizacja .NET z poprawkami bezpieczeństwa”).",
            "3. Po scaleniu uruchom workflow `wydanie` i zatwierdź je w environment `release`.",
        ]
    if meta.get("support-phase") == "eol":
        lines += ["", f"Kanał .NET {meta.get('channel-version')} nie jest już wspierany (support-phase: eol): trzeba przejść na nowszy .NET."]
    lines += ["", "Zgłoszenie założył workflow `kontrola-dotnet` na podstawie oficjalnych metadanych wydań .NET (SEC-30)."]
    return title, "\n".join(lines)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--dry-run", action="store_true")
    args = ap.parse_args()
    repo = os.environ.get("REPO") or gh("repo", "view", "--json", "nameWithOwner", "--jq", ".nameWithOwner").strip()

    tag, sdk = released_sdk(repo)
    channel = ".".join(sdk.split(".")[:2])
    meta = load_metadata(channel)
    runtime, newer, eol = find_findings(meta, sdk)
    print(f"{tag}: SDK {sdk}, runtime {runtime}; najnowszy runtime {meta.get('latest-runtime')}, "
          f"nowszych łatek bezpieczeństwa: {len(newer)}, wsparcie: {meta.get('support-phase')}")
    if not newer and not eol:
        return

    title, body = issue_text(tag, sdk, runtime, newer, meta)
    open_titles = json.loads(gh("issue", "list", "--repo", repo, "--state", "open", "--limit", "200", "--json", "title"))
    if any(i["title"] == title for i in open_titles):
        print(f"Zgłoszenie już jest otwarte: {title}")
        return
    if args.dry_run:
        print(f"[dry-run] {title}\n\n{body}")
        return
    print(gh("issue", "create", "--repo", repo, "--title", title, "--body", body).strip())


if __name__ == "__main__":
    sys.exit(main())
