#!/usr/bin/env python3
"""Make a new, history-free evaluation tree. No Git/GitHub writes or deployments."""
import argparse
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile

HERE = Path(__file__).resolve().parent
PROTECTED = {
    "Assets/Editor/Automation/TelemetryEnrollmentBuild.cs": "PublicAndroidBuild.cs.in",
    "scripts/build-android.sh": "build-android.sh.in",
    "README.md": "README.public.md",
}
UNITY = {"Assets", "Packages", "ProjectSettings"}
BLOCKED = {".git", ".github", "artifacts", "Library", "UserSettings", "Logs", "Builds", "secrets", "shared_prefs"}
PRIVATE_SUFFIXES = {".aab", ".apk", ".db", ".sqlite", ".keystore", ".jks", ".p12", ".pfx", ".key", ".pem", ".log"}
PRIVATE_NAMES = {"capstone-enrollment-config.json", "telemetry-build.json", "telemetrybuildmetadata.json", "google-services.json", "local.properties", ".env"}
PRODUCT_ROOTS = UNITY | {"scripts", "server", "tests"}
INTERNAL_PATHS = {"scripts/README.md", "scripts/fetch-play-rc8.ps1", "server/ANALYTICS.md",
                  "server/OPERATIONS.md", "server/README.md"}
WITHHELD_AUDIO = {"GardenTheme.ogg", "GardenNightTheme.ogg", "P24-story.wav"}


def replace_one(text, pattern, replacement):
    result, count = re.subn(pattern, replacement, text, flags=re.MULTILINE)
    if count != 1:
        raise ValueError("Public edit no longer matches exactly once. Review the changed input.")
    return result


def public_text(name, text, version):
    if name == ".gitattributes":
        text = text.replace("# Large optional binary art can be added through Git LFS later.",
                            "# Store evaluation media directly so source ZIP downloads include all assets.")
        return text.replace("filter=lfs diff=lfs merge=lfs -text", "binary")
    if name.endswith("/DebugAccess.cs"):
        # The isolated evaluation app needs no beta PIN. Preserve the Editor
        # validation hooks and the normal opt-in toggle for local demo tools.
        text = replace_one(text, r'^using System.Security.Cryptography;\nusing System.Text;\n', '')
        text = replace_one(text, r'^        const string Verifier="[a-f0-9]{64}";\n', '')
        text = replace_one(text, r'^            if\(value==null \|\| value.Length!=8\)[\s\S]*?^        \}',
                           '            return false;\n        }')
        return replace_one(text, r'^            return PlayerPrefs.GetInt\(key,fallback\);$',
                           '            if(key==AuthorizedKey)return 1; // Local evaluation tools\n'
                           '            return PlayerPrefs.GetInt(key,fallback);')
    if name.endswith("/PersonalizationClient.cs"):
        # No enrollment lookup or retry loop on the evaluator's device.
        return replace_one(text, r'(static bool CollectionContextAllowed\s*\{\s*get\s*\{\n)[\s\S]+?InputMode==PlatformInputMode.Live;$',
                           r'\1#if UNITY_EDITOR\n'
                           '                if(Application.isPlaying && !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("CAPSTONE_PERSONALIZATION_TEST_ROOT")))return true;\n'
                           '#endif\n                return false;')
    if name.endswith("/MockupApplication.cs"):
        text = replace_one(text, r'^#if UNITY_ANDROID && !UNITY_EDITOR && CAPSTONE_PLAY_DISTRIBUTION\n'
                           r' +if \(Application.isPlaying\) AndroidPlatformBridge.InitializePlayUpdatePrompt\(\);\n#endif\n', '')
        return replace_one(text, r'^            ParticipantCodeBadge.Ensure\(transform\);$',
                           r'#if UNITY_EDITOR\n\g<0>\n#endif')
    if name.endswith("/SensorRawDisplay.cs"):
        text = replace_one(text, r'            RowControl\(content, "문의 및 오류제보", [^\n]*\n[^\n]*\n *\.name = "Settings.ContactSupport";\n\n', '')
        return replace_one(text, r'^            Transform participation = Section\(content, "Participant code section",[\s\S]*?'
                           r'participantCodeCopyLabel = participantCodeCopy.GetComponentInChildren<Text>\(\);$',
                           r'#if UNITY_EDITOR\n\g<0>\n#endif')
    if name.endswith("/GardenMusicProfile.asset"):
        for key in ("homeGarden", "activity", "settings", "night"):
            text = replace_one(text, rf'^(  {key}: )\{{fileID: 8300000, guid: [a-f0-9]{{32}}, type: 3\}}$', r'\1{fileID: 0}')
    if name == "ProjectSettings/ProjectSettings.asset":
        for pattern, replacement in [
            (r'^    Android: com\.[a-z][a-z0-9.]+$', '    Android: com.capstonedesign2026.evaluation'),
            (r'^  bundleVersion: .+$', '  bundleVersion: '+version+'-evaluation'),
            (r'^  AndroidBundleVersionCode: \d+$', '  AndroidBundleVersionCode: 1'),
            (r'^  productName: .+$', '  productName: Mind Garden Evaluation'),
            (r'^  AndroidKeystoreName:.*$', '  AndroidKeystoreName: '),
            (r'^  AndroidKeyaliasName:.*$', '  AndroidKeyaliasName: '),
            (r'^  androidUseCustomKeystore: [01]$', '  androidUseCustomKeystore: 0'),
        ]:
            text = replace_one(text, pattern, replacement)
    return text


def regular_under(root, name):
    path = root / name
    if path.resolve() != path or not path.is_file():
        raise ValueError("Unexpected or missing input: " + name)
    return path


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=Path, required=True, help="Development checkout")
    parser.add_argument("--unity-source", type=Path, help="Optional frozen Unity build inputs for the selected release")
    parser.add_argument("--version", required=True, help="Example: 1.0-rc9")
    parser.add_argument("--output", type=Path, required=True, help="New directory")
    args = parser.parse_args()
    source = args.source.resolve()
    unity = (args.unity_source or source).resolve()
    out = args.output.absolute()
    if not re.fullmatch(r'[A-Za-z0-9][A-Za-z0-9.-]{0,39}', args.version):
        parser.error("Invalid version")
    if out.exists() or not out.parent.is_dir() or out.parent.resolve() != out.parent:
        parser.error("Use a new directory under an existing nonsymlink parent")
    names = (HERE / 'approved-paths.txt').read_text().splitlines()
    if len(names) != len(set(names)):
        parser.error("Duplicate approved path")
    listed = {os.fsdecode(n) for n in subprocess.check_output(
        ['git', '-C', str(source), 'ls-files', '-co', '--exclude-standard', '-z']).split(b'\0') if n}
    # A new runtime file may be a dependency of existing code or scenes. Require
    # an explicit include/exclude decision instead of silently dropping it.
    undecided = sorted(name for name in listed.difference(names, INTERNAL_PATHS)
                       if Path(name).parts[0] in PRODUCT_ROOTS
                       and not name.startswith("scripts/public-evaluation/")
                       and Path(name).name.removesuffix(".meta") not in WITHHELD_AUDIO)
    if undecided:
        parser.error("Review new application, server or test paths before export:\n" + "\n".join(undecided))
    copied = removed = 0
    with tempfile.TemporaryDirectory(dir=out.parent) as temp:
        tree = Path(temp) / "candidate"
        tree.mkdir()
        for name in names:
            path = Path(name)
            if (path.is_absolute() or '..' in path.parts or BLOCKED.intersection(path.parts)
                    or path.suffix.lower() in PRIVATE_SUFFIXES or path.name.lower() in PRIVATE_NAMES
                    or path.name.removesuffix('.meta') in WITHHELD_AUDIO):
                raise ValueError("Forbidden path on approved list: "+name)
            dst = tree / name
            if name in PROTECTED:
                src = regular_under(HERE, PROTECTED[name])
            else:
                if name not in listed or not (source / name).exists():
                    removed += 1
                    continue
                regular_under(source, name)
                src = regular_under(unity if path.parts[0] in UNITY else source, name)
            dst.parent.mkdir(parents=True, exist_ok=True)
            if name in {'.gitattributes', 'Assets/Scripts/Runtime/DebugAccess.cs', 'Assets/Scripts/Runtime/SensorRawDisplay.cs',
                        'Assets/Resources/Audio/GardenMusicProfile.asset', 'ProjectSettings/ProjectSettings.asset',
                        'Assets/Scripts/Runtime/MockupApplication.cs', 'Assets/Scripts/Runtime/PersonalizationClient.cs'}:
                dst.write_text(public_text(name, src.read_text(), args.version))
                shutil.copymode(src, dst)
            else:
                shutil.copy2(src, dst)
            if name == "README.md":
                dst.write_text(dst.read_text().replace("@VERSION@", args.version))
            if name == "scripts/build-android.sh":
                dst.chmod(0o755)
            if dst.stat().st_size < 1024 and dst.read_bytes().startswith(b'version https://git-lfs.github.com/spec/'):
                raise ValueError("LFS object missing: " + name)
            copied += 1
        maintenance = tree / "maintenance"
        maintenance.mkdir()
        for item in ("export.py", "approved-paths.txt", "PublicAndroidBuild.cs.in", "build-android.sh.in", "README.public.md", "README.md"):
            shutil.copy2(regular_under(HERE, item), maintenance / item)
            copied += 1
        os.rename(tree, out)
    print(f"{copied} files exported, {removed} paths absent from the source. Review the diff before publishing.")


if __name__ == "__main__":
    main()
