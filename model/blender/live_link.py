"""Minimal live link for a Blender UI session: run Python sent from this machine, on Blender's main thread.

py -3 model/build.py open

Listens on 127.0.0.1:9876 only. Protocol (client: py -3 model/build.py live <script.py>): the client sends one JSON object
{"type": "execute_code", "params": {"code": "..."}}; the reply is {"status": "success", "result": {"output": stdout}}
or {"status": "error", "message": traceback}. Code runs inside a bpy.app.timers callback, so it may change the
scene; the UI redraws afterwards.
"""
import contextlib
import io
import json
import queue
import socket
import threading
import traceback

import bpy

HOST, PORT = "127.0.0.1", 9876
_jobs = queue.Queue()


def _handle(conn):
    try:
        conn.settimeout(15)
        data = b""
        request = None
        while request is None:
            chunk = conn.recv(65536)
            if not chunk:
                break
            data += chunk
            try:
                request = json.loads(data.decode("utf-8"))
            except ValueError:
                continue
        if request is None:
            return
        box, done = {}, threading.Event()
        _jobs.put((request, box, done))
        done.wait(600)
        reply = box.get("reply", {"status": "error", "message": "timed out waiting for Blender"})
        conn.sendall(json.dumps(reply, ensure_ascii=False).encode("utf-8"))
    except Exception:
        traceback.print_exc()
    finally:
        conn.close()


def _serve():
    srv = socket.socket(socket.AF_INET, socket.SOCK_STREAM)
    srv.setsockopt(socket.SOL_SOCKET, socket.SO_REUSEADDR, 1)
    srv.bind((HOST, PORT))
    srv.listen(4)
    while True:
        conn, _ = srv.accept()
        threading.Thread(target=_handle, args=(conn,), daemon=True).start()


def _pump():
    while not _jobs.empty():
        request, box, done = _jobs.get()
        out = io.StringIO()
        try:
            code = request["params"]["code"]
            with contextlib.redirect_stdout(out):
                exec(compile(code, "<live-link>", "exec"), {"bpy": bpy, "__name__": "__live_link__"})
            box["reply"] = {"status": "success", "result": {"output": out.getvalue()}}
        except Exception:
            box["reply"] = {"status": "error", "message": traceback.format_exc(), "output": out.getvalue()}
        finally:
            done.set()
        for window in bpy.context.window_manager.windows:
            for area in window.screen.areas:
                area.tag_redraw()
    return 0.1


def _material_preview():
    for window in bpy.context.window_manager.windows:
        for area in window.screen.areas:
            if area.type == 'VIEW_3D':
                for space in area.spaces:
                    if space.type == 'VIEW_3D':
                        space.shading.type = 'MATERIAL'
                        space.clip_end = 5000.0
    return None


threading.Thread(target=_serve, daemon=True).start()
bpy.app.timers.register(_pump, persistent=True)
bpy.app.timers.register(_material_preview, first_interval=1.0)
print(f"LIVE_LINK listening on {HOST}:{PORT}")
