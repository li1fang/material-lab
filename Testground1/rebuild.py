"""Recompile the gameplay DLL and assemble a new playable copy beside the original kit."""
import argparse
import hashlib
import json
import shutil
import subprocess
import tempfile
from pathlib import Path


def sha(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest().upper()


def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--kit", required=True, type=Path, help="Extracted Windows release with Player/ and kit.json")
    parser.add_argument("--output", required=True, type=Path, help="New directory for the rebuilt copy")
    parser.add_argument("--editor", type=Path, default=Path("C:/Program Files/Unity/Hub/Editor/7000.0.0a20/Editor"))
    args = parser.parse_args()
    here = Path(__file__).resolve().parent
    kit, output = args.kit.resolve(), args.output.resolve()
    if output.exists() or output.is_relative_to(kit) or output.is_relative_to(here):
        parser.error("Choose a new output directory outside the source and reference kit.")
    metadata = read(kit/"kit.json")
    dll = Path("Player/Managed/Assembly-CSharp.dll")
    if sha(kit/dll) != metadata["assembly"]:
        parser.error("The reference player differs from its assembly lock.")
    data = args.editor.resolve()/"Data"
    sdk = data/"DotNetSdk"
    compiler = sdk/"sdk/10.0.303/Roslyn/bincore/csc.dll"
    options = read(here/"compile-options.json")
    refs = [data/p for p in options["editorReferences"]]
    refs += [kit/"Player/Managed"/p for p in options["playerReferences"]]
    sources = sorted((here/"Source").glob("*.cs"))
    hashes = {p.name:sha(p) for p in sources}
    if not sources:
        parser.error("Missing Source/*.cs")
    for path in [compiler, sdk/"dotnet.exe", *refs]:
        if not path.is_file():
            parser.error(f"Missing compiler or reference: {path}")
    output.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=output.parent) as scratch:
        work = Path(scratch)
        assembly = work/dll.name
        flags = ["/target:library", "/langversion:9.0", "/nostdlib+", "/unsafe+",
                 "/optimize+", "/deterministic", "/utf8output", f'/out:"{assembly}"']
        flags += ["/define:"+symbol for symbol in options["defines"]]
        flags += [f'/reference:"{p}"' for p in refs]
        flags += [f'"{p}"' for p in sources]
        rsp = work/"csc.rsp"
        rsp.write_text("\n".join(flags), encoding="utf-8-sig")
        subprocess.run([sdk/"dotnet.exe", "exec", compiler, "/noconfig", "@"+str(rsp)], check=True)
        staged = work/"kit"
        shutil.copytree(kit, staged, ignore=shutil.ignore_patterns("logs", "verification.json", "Source"))
        shutil.copy2(assembly, staged/dll)
        shutil.copy2(here/"Run.ps1", staged/"Run.ps1")
        shutil.copy2(here/"wall-pair.json", staged/"wall-pair.json")
        metadata.update(referenceAssembly=metadata["assembly"], assembly=sha(assembly),
                        build="local-"+metadata["build"], sourceModified=hashes!=read(here/"Source/members.json"))
        (staged/"kit.json").write_text(json.dumps(metadata, indent=2), encoding="utf-8")
        (staged/"source-hashes.json").write_text(json.dumps(hashes, indent=2), encoding="utf-8")
        staged.rename(output)
    print(output)


if __name__ == "__main__":
    main()
