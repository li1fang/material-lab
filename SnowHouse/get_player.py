"""Install the tested snow-house Windows player without a Unity Editor."""
import argparse
import json
from pathlib import Path
import shutil
import tempfile
import urllib.request
import zipfile
from build import ARCHIVE, HERE, URL, digest


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    output = args.output.resolve()
    if output.exists():
        parser.error("Choose a new directory.")
    output.parent.mkdir(parents=True, exist_ok=True)
    lock = json.loads((HERE/"evidence/run.json").read_text(encoding="utf-8"))
    refill = json.loads((HERE/"evidence/refill/summary.json").read_text(encoding="utf-8"))
    with tempfile.TemporaryDirectory(dir=output.parent) as tmp:
        work = Path(tmp)
        archive = work/"reference.zip"
        urllib.request.urlretrieve(URL, archive)
        if digest(archive) != ARCHIVE:
            raise ValueError("Testground 1 release checksum mismatch")
        player = work/"snow-house"
        player.mkdir()
        with zipfile.ZipFile(archive) as kit:
            for name in kit.namelist():
                if name.startswith(("Player/","Notices/","CAD/")) or name in ("LICENSE.md","NOTICES.md"):
                    kit.extract(name, player)
        with zipfile.ZipFile(HERE/"Windows/verified-overlay.zip") as overlay:
            for name in ("Player/Managed/Assembly-CSharp.dll","kit.json","source-hashes.json"):
                overlay.extract(name, player)
        shutil.copy2(HERE/"Weather/weather",player/"Player/weather")
        # Match the Windows checkout used for the verified player regardless of Git EOL settings.
        for recipe in (HERE/"CAD").glob("*.json"):
            (player/"CAD"/recipe.name).write_bytes(recipe.read_text(encoding="utf-8").replace("\n","\r\n").encode("utf-8"))
        if digest(player/"Player/Managed/Assembly-CSharp.dll") != refill["assemblySha256"] or digest(player/"Player/weather") != lock["weatherSha256"]:
            raise ValueError("Snow-house assembly or weather bundle checksum mismatch")
        player.rename(output)
    print(output)


if __name__ == "__main__":
    main()
