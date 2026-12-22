#!/usr/bin/env python3
"""Model of the bucket wheel excavator.

py -3 model/make.py run            build, texture and render in the background -> model/renders
py -3 model/make.py open           open a Blender window that listens for "live"
py -3 model/make.py live           build and texture in that window
py -3 model/make.py game           model and textures -> Unity -> AssetBundles; then tools/build.ps1 packs the mod

model/local.json holds the paths: {"blender": "D:/Blender/blender.exe", "unity": "...", "unity_project": "...", "game": "..."}
unity_project: src/ExampleMod.Unity of the MaFi modding example, set up as LandfillShip/model/README.md tells.
"""
import json
import os
import shutil
import socket
import subprocess
import sys

MODEL = os.path.dirname(os.path.abspath(__file__)).replace("\\", "/") + "/"
BLENDER = "C:/Program Files/Blender Foundation/Blender 4.5/blender.exe"
UNITY = "C:/Program Files/Unity/Hub/Editor/6000.0.66f1/Editor/Unity.exe"
GAME = "C:/Program Files (x86)/Steam/steamapps/common/Captain of Industry"
PROJECT = ""
if os.path.exists(MODEL + "local.json"):
    with open(MODEL + "local.json", encoding="utf-8-sig") as f:
        LOCAL = json.load(f)
    BLENDER, UNITY, GAME = LOCAL.get("blender", BLENDER), LOCAL.get("unity", UNITY), LOCAL.get("game", GAME)
    PROJECT = LOCAL.get("unity_project", PROJECT).rstrip("/")


def code(names):
    out = [f"MODEL = {MODEL!r}"]
    for n in names:
        with open(f"{MODEL}blender/{n}.py", encoding="utf-8") as f:
            out.append(f.read())
    return "\n\n".join(out)


def blender(names):
    os.makedirs(MODEL + "renders", exist_ok=True)
    driver = MODEL + "renders/_driver.py"
    with open(driver, "w", encoding="utf-8") as f:
        f.write("import bpy\nfor o in list(bpy.data.objects): bpy.data.objects.remove(o)\n" + code(names))
    return subprocess.run([BLENDER, "-b", "--factory-startup", "--python-exit-code", "1", "--python", driver]).returncode


def icons():
    """Pictures from Blender -> icons with the dark outline of the game."""
    out = os.path.dirname(MODEL[:-1]) + "/unity/Assets/BucketWheelExcavator/Icons/"
    os.makedirs(out, exist_ok=True)
    for name in ("Excavator", "Station", "Substation", "Parts", "Cables"):
        subprocess.run([sys.executable, MODEL + "icons/finish.py", "one", f"{MODEL}renders/icon_{name}.png", out + name + ".png"], check=True)


def unity():
    """Our files into the Unity project, the prefab and the bundles there, our bundle back."""
    if not os.path.isdir(PROJECT + "/Assets"):
        sys.exit("unity_project is not set in model/local.json")
    repo = os.path.dirname(MODEL[:-1])
    shutil.copytree(repo + "/unity", PROJECT, dirs_exist_ok=True)
    log = MODEL + "renders/unity.log"
    result = subprocess.run([UNITY, "-batchmode", "-quit", "-projectPath", PROJECT, "-executeMethod",
                             "BucketWheelExcavator.Editor.BweBundleBuild.Build", "-logFile", log],
                            env={**os.environ, "COI_ROOT": GAME, "BWE_PREVIEW": MODEL + "renders"}).returncode
    with open(log, encoding="utf-8", errors="replace") as f:
        print("".join(line for line in f if line.startswith("BWE ") or "error CS" in line or "Exception" in line))
    if result:
        sys.exit(f"Unity failed, see {log}")
    out = repo + "/AssetBundles/"
    shutil.rmtree(out, ignore_errors=True)
    os.makedirs(out)
    for name in os.listdir(PROJECT + "/AssetBundles"):
        path = PROJECT + "/AssetBundles/" + name
        if not name.endswith(".manifest"):
            continue
        with open(path, encoding="utf-8", errors="replace") as f:
            ours = "- Assets/BucketWheelExcavator/" in f.read()
        if ours:
            shutil.copy2(path, out)
            shutil.copy2(path[:-len(".manifest")], out)
    print("bundles:", {n: os.path.getsize(out + n) for n in os.listdir(out)})


def main():
    cmd = sys.argv[1] if len(sys.argv) > 1 else ""
    if cmd == "run":
        sys.exit(blender(["parts", "build_bwe", "build_station", "build_tarp", "texture", "render"]))
    elif cmd == "game":
        if blender(["parts", "build_bwe", "build_station", "build_tarp", "texture", "export_bwe", "icons"]):
            sys.exit(1)
        icons()
        subprocess.run([sys.executable, MODEL + "tex/to_unity.py"], check=True)
        unity()
    elif cmd == "open":
        subprocess.Popen([BLENDER, "--python", MODEL + "blender/live_link.py"])
    elif cmd == "live":
        with socket.create_connection(("127.0.0.1", 9876), timeout=5) as conn:
            conn.sendall(json.dumps({"type": "execute_code", "params": {"code": code(["parts", "build_bwe", "build_station", "build_tarp", "texture", "demo"])}}).encode("utf-8"))
            conn.settimeout(600)
            data = b""
            while chunk := conn.recv(65536):
                data += chunk
        reply = json.loads(data.decode("utf-8"))
        print(reply.get("result", reply).get("output", ""), reply.get("message", ""))
        sys.exit(reply.get("status") != "success")
    else:
        sys.exit(__doc__)


if __name__ == "__main__":
    main()
