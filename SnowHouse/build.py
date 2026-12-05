"""Build the Windows snow house from the public Testground 1 release and this checkout."""
import argparse
import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import urllib.request
import zipfile

HERE = Path(__file__).resolve().parent
TAG = "testground-1-v1.0.0"
URL = f"https://github.com/li1fang/material-lab/releases/download/{TAG}/Material-Lab-Testground1-v1.0.0-Windows.zip"
ARCHIVE = "e8bb93793910f27e29e5c05efc5d6572bd8f2daa634eb08b6ae718ea2b69e553"

def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()

def hook(file, before, after):
    code = file.read_text(encoding="utf-8-sig")
    if code.count(before) != 1:
        raise ValueError(f"Unexpected Testground 1 source in {file.name}")
    file.write_text(code.replace(before, after), encoding="utf-8")

def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path)
    parser.add_argument("--archive", type=Path, help="Optional already downloaded release ZIP")
    parser.add_argument("--editor", type=Path, default=Path("C:/Program Files/Unity/Hub/Editor/7000.0.0a20/Editor"))
    args = parser.parse_args()
    output = args.output.resolve()
    if output.exists():
        parser.error("Use a fresh output directory.")
    output.parent.mkdir(parents=True, exist_ok=True)
    bundle = HERE/"Weather/weather"
    if digest(bundle) != "5d1b1cc0913fdfac74d0ad92afe67e969ed91a4011ec45b625013ebbec7f0451":
        raise ValueError("Weather bundle checksum mismatch")
    with tempfile.TemporaryDirectory(dir=output.parent) as tmp:
        tmp = Path(tmp)
        archive = args.archive or tmp/"release.zip"
        if not args.archive:
            urllib.request.urlretrieve(URL, archive)
        if digest(archive) != ARCHIVE:
            raise ValueError("Testground 1 release checksum mismatch")
        kit = tmp/"kit"
        with zipfile.ZipFile(archive) as files:
            files.extractall(kit)
        stage = tmp/"build-input"
        shutil.copytree(HERE.parent/"Testground1", stage)
        sources = stage/"Source"
        for name, expected in json.loads((sources/"members.json").read_text(encoding="utf-8-sig")).items():
            if digest(sources/name).upper() != expected.upper():
                raise ValueError("Material source differs: " + name)
        for source in (HERE/"Runtime").glob("*.cs"):
            shutil.copyfile(source, sources/source.name)
        hook(sources/"GroundPlaygroundHouses.cs", "SetUpFacade(start,args);", "SetUpFacade(start,args); StartHouseSnow(start,args);")
        # Backport the shared concrete contact fix without rewriting the frozen v1 sources.
        hook(sources/"ContactSpall.cs", ".First().Normal;", ".Select(f=>f.Normal).FirstOrDefault();\n            if(normal.sqrMagnitude<.0001f)return false;")
        hook(sources/"HouseWitness.cs", "var run=proof!=null?", "var run=houseSnow ? ExerciseHouseSnow() : proof!=null?")
        hook(sources/"HouseFacade.cs", 'File.ReadAllText(Path.Combine(Application.dataPath,"..","facade.json"))',
             'File.ReadAllText(GetHouseArg(Environment.GetCommandLineArgs(),"--snow-cad") ?? Path.Combine(Application.dataPath,"..","facade.json"))')
        options = stage/"compile-options.json"
        opts = json.loads(options.read_text(encoding="utf-8-sig"))
        opts["playerReferences"].append("UnityEngine.AssetBundleModule.dll")
        options.write_text(json.dumps(opts), encoding="utf-8")
        subprocess.run([sys.executable,stage/"rebuild.py","--kit",kit,"--output",output,"--editor",args.editor],check=True)
    shutil.copyfile(bundle, output/"Player/weather")
    shutil.copytree(HERE/"CAD", output/"CAD", dirs_exist_ok=True)

if __name__ == "__main__":
    main()
