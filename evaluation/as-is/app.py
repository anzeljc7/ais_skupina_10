"""Local-only AS-IS workstation. Run with Python 3.10+."""
import argparse
import json
import mimetypes
import re
import threading
import webbrowser
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from urllib.parse import urlsplit
from uuid import uuid4

from evaluate import export, results
from workflow import (available, complete, current, documents, lookup, new_run,
                      read, require, update, view)

HOME = Path(__file__).resolve().parent
LOCK = threading.Lock()


class Store:
    def __init__(self, base):
        self.base = base

    def path(self, key):
        require(isinstance(key, str) and re.fullmatch(r"study|practice-[a-f0-9]{32}", key))
        return self.base / key / "record.json"

    def load(self, key):
        path = self.path(key)
        require(path.is_file(), "Meritve ni mogoče najti.")
        return read(path)

    def save(self, key, run):
        path = self.path(key)
        path.parent.mkdir(parents=True, exist_ok=True)
        temp = path.with_suffix(".tmp")
        temp.write_text(json.dumps(run, ensure_ascii=False, indent=2), encoding="utf-8")
        temp.replace(path)

    def api(self, route, data):
        if route == "/api/home":
            items = []
            for p in self.base.glob("*/record.json"):
                key = p.parent.name
                run = self.load(key)
                items.append(dict(key=key, created=run["created"], **{k: v for k, v in view(run).items()
                    if k in ("practice", "done", "count", "finished", "agent", "status")}))
            return dict(practice=available("development"), runs=sorted(items, key=lambda x: -x["created"]))
        key = data.get("key")
        if route == "/api/new":
            formal = data.get("formal") is True
            key = "study" if formal else "practice-" + uuid4().hex
            require(not self.path(key).exists(), "Končna meritev že obstaja. Nadaljuj obstoječo.")
            run = new_run(formal, data.get("practice"), data.get("agent"), data.get("technician"))
            self.save(key, run)
        else:
            run = self.load(key)
            if route == "/api/action":
                require(run["revision"] == data.get("revision"), "Primer je spremenjen v drugem oknu. Osveži stran.")
                if data.get("action") in ("start", "resume"):
                    for p in self.base.glob("*/record.json"):
                        if p.parent.name != key:
                            other = current(read(p))
                            require(not other or other["status"] != "active",
                                    "Druga ura že teče. Osveži stran in jo najprej ustavi.")
                update(run, data)
                run["revision"] += 1
                self.save(key, run)
            elif route == "/api/lookup":
                c = current(run)
                require(c and c["status"] == "active" and c["stage"] in ("registry", "technician", "premium"))
                return lookup(data.get("kind"), data.get("query"))
            else:
                require(route == "/api/load")
        response = dict(key=key, **view(run))
        if complete(run):
            directory = self.path(key).parent
            if not all((directory / f).exists() for f in ("metrics.csv", "report.md")):
                export(run, directory)
            response["rows"] = results(run)
        return response

    def file(self, path):
        if path in ("/", "/app.js", "/style.css", "/desk.svg"):
            return HOME / "static" / (path[1:] or "index.html"), False
        parts = path.split("/")
        require(len(parts) == 4)
        _, kind, key, name = parts
        run = self.load(key)
        if kind == "export":
            require(complete(run) and name in ("record.json", "metrics.csv", "report.md"))
            return self.path(key).parent / name, True
        c = current(run)
        require(kind == "doc" and c and c["status"] == "active")
        index, _, name = name.partition("-")
        require(index == str(len(run["cases"]) - 1))
        files = documents(run, c)
        require(name.isdigit() and int(name) < len(files))
        return files[int(name)][1], False


class Handler(BaseHTTPRequestHandler):
    def send(self, code, body, mime, filename=None):
        self.send_response(code)
        self.send_header("Content-Type", mime)
        self.send_header("Content-Length", str(len(body)))
        self.send_header("Cache-Control", "no-store")
        self.send_header("X-Content-Type-Options", "nosniff")
        self.send_header("Cross-Origin-Resource-Policy", "same-origin")
        self.send_header("X-Frame-Options", "SAMEORIGIN")
        if filename:
            self.send_header("Content-Disposition", f'attachment; filename="{filename}"')
        self.end_headers()
        self.wfile.write(body)

    def handle_request(self, post):
        path = urlsplit(self.path).path
        try:
            port = self.server.server_port
            host = self.headers.get("Host")
            require(host in (f"127.0.0.1:{port}", f"localhost:{port}"))
            if post:
                require(self.headers.get("Origin", "http://" + host) == "http://" + host)
                size = int(self.headers.get("Content-Length", "0"))
                require(self.headers.get_content_type() == "application/json" and 0 < size <= 160000)
                data = json.loads(self.rfile.read(size))
                require(isinstance(data, dict))
                with LOCK:
                    response = self.server.store.api(path, data)
                body = json.dumps(response).encode()
                mime, filename = "application/json", None
            else:
                with LOCK:
                    file, download = self.server.store.file(path)
                    body = file.read_bytes()
                mime = {".js": "text/javascript", ".css": "text/css", ".svg": "image/svg+xml",
                        ".txt": "text/plain", ".pdf": "application/pdf"}.get(file.suffix)
                mime = mime or mimetypes.guess_type(file.name)[0] or "application/octet-stream"
                if mime.startswith("text/"):
                    mime += "; charset=utf-8"
                filename = file.name if download else None
        except (ValueError, FileNotFoundError) as e:
            return self.send(400, json.dumps({"error": str(e)}).encode(), "application/json")
        except OSError:
            return self.send(500, b'{"error":"Preveri dostop do datotek in prostor na disku."}', "application/json")
        self.send(200, body, mime, filename)

    def do_GET(self):
        self.handle_request(False)

    def do_POST(self):
        self.handle_request(True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--port", type=int, default=8765)
    parser.add_argument("--results", type=Path, default=HOME / "results")
    parser.add_argument("--open", action="store_true")
    args = parser.parse_args()
    server = ThreadingHTTPServer(("127.0.0.1", args.port), Handler)
    server.store = Store(args.results)
    url = f"http://127.0.0.1:{server.server_port}/"
    print(url, flush=True)
    if args.open:
        webbrowser.open(url)
    try:
        server.serve_forever()
    except KeyboardInterrupt:
        pass
    finally:
        server.server_close()
