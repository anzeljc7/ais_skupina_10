"""What the customer portal does, for the end-to-end test of the customer's path: login through Keycloak (client
customer-portal, authorization code with PKCE), REST calls to the gateway (http://localhost:8090) and the SignalR hub
/hubs/customer over WebSocket (JSON protocol). Standard library only.
"""
from __future__ import annotations

import base64
import hashlib
import html
import http.cookiejar
import json
import os
import re
import secrets
import socket
import threading
import time
import urllib.error
import urllib.parse
import urllib.request
from typing import Callable

GATEWAY_URL = os.environ.get("GATEWAY_URL", "http://localhost:8090").rstrip("/")
# the token endpoint of the realm (as in conftest.py); the login page is next to it
TOKEN_URL = os.environ.get("TOKEN_URL", "http://localhost:8180/realms/ais10/protocol/openid-connect/token")
TEST_USER_PASSWORD = os.environ.get("TEST_USER_PASSWORD", "geslo-dev")
CLIENT_ID = "customer-portal"
REDIRECT_URI = "http://localhost:4200/"
RECORD_SEPARATOR = "\x1e"
WEBSOCKET_GUID = "258EAFA5-E914-47DA-95CA-C5AB0DC85B11"


class LocalhostIsSecure(http.cookiejar.DefaultCookiePolicy):
    """Browsers send Secure cookies to http://localhost (a secure context); Python's cookiejar does not by default.
    Keycloak marks its login cookies Secure, so without this the login fails with cookie_not_found."""

    def return_ok_secure(self, cookie, request):
        return urllib.parse.urlparse(request.get_full_url()).hostname == "localhost" or \
            super().return_ok_secure(cookie, request)


class NoRedirect(urllib.request.HTTPRedirectHandler):
    """The login ends with a redirect to the portal (which need not run); the code is taken from its Location."""

    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


def login(username: str) -> str:
    """Logs the customer in like the portal does; returns the access token (audience applications, offers, policies,
    notifications; realm role stranka)."""
    verifier = secrets.token_urlsafe(48)
    challenge = base64.urlsafe_b64encode(hashlib.sha256(verifier.encode()).digest()).rstrip(b"=").decode()
    state = secrets.token_urlsafe(16)
    auth_url = TOKEN_URL.rsplit("/", 1)[0] + "/auth?" + urllib.parse.urlencode({
        "client_id": CLIENT_ID, "response_type": "code", "redirect_uri": REDIRECT_URI, "scope": "openid",
        "state": state, "code_challenge": challenge, "code_challenge_method": "S256"})
    opener = urllib.request.build_opener(urllib.request.HTTPCookieProcessor(
        http.cookiejar.CookieJar(policy=LocalhostIsSecure())), NoRedirect)
    with opener.open(auth_url, timeout=15) as response:
        page = response.read().decode()
    action = re.search(r'<form[^>]*id="kc-form-login"[^>]*action="([^"]+)"', page)
    assert action, "Keycloak did not show its login form"
    form = urllib.parse.urlencode({"username": username, "password": TEST_USER_PASSWORD}).encode()
    try:
        opener.open(html.unescape(action.group(1)), data=form, timeout=15).read()
        raise AssertionError(f"login of {username} did not redirect to the portal (wrong password?)")
    except urllib.error.HTTPError as e:
        location = e.headers.get("Location") or ""
    query = urllib.parse.parse_qs(urllib.parse.urlparse(location).query)
    assert query.get("state") == [state] and query.get("code"), f"login of {username}: unexpected redirect {location!r}"
    form = urllib.parse.urlencode({"grant_type": "authorization_code", "client_id": CLIENT_ID, "code": query["code"][0],
                                   "redirect_uri": REDIRECT_URI, "code_verifier": verifier}).encode()
    with urllib.request.urlopen(urllib.request.Request(TOKEN_URL, data=form), timeout=15) as response:
        return json.loads(response.read())["access_token"]


class Response:
    def __init__(self, status: int, headers, body: bytes):
        self.status, self.headers, self.body = status, headers, body

    def json(self) -> dict:
        return json.loads(self.body) if self.body else {}


def call(method: str, path: str, token: str | None = None, body: bytes | None = None,
         headers: dict[str, str] | None = None) -> Response:
    """A request to the gateway; HTTP errors are returned, not raised."""
    request = urllib.request.Request(f"{GATEWAY_URL}{path}", data=body, method=method, headers=dict(headers or {}))
    if token:
        request.add_header("Authorization", f"Bearer {token}")
    try:
        with urllib.request.urlopen(request, timeout=30) as response:
            return Response(response.status, response.headers, response.read())
    except urllib.error.HTTPError as e:
        return Response(e.code, e.headers, e.read())


def send_json(method: str, path: str, token: str, value: dict) -> Response:
    return call(method, path, token, json.dumps(value).encode(), {"Content-Type": "application/json"})


class Hub:
    """The customer's SignalR connection: negotiate, then WebSocket with the token in the access_token query (browsers
    cannot set headers on a WebSocket). Collects every invocation as (target, argument); answers WebSocket pings and
    sends SignalR pings, so the server does not drop the connection (client timeout 30 s)."""

    def __init__(self, token: str):
        negotiated = call("POST", "/hubs/customer/negotiate?negotiateVersion=1", token)
        assert negotiated.status == 200, f"negotiate: HTTP {negotiated.status} {negotiated.body[:200]!r}"
        negotiate = negotiated.json()
        assert any(t["transport"] == "WebSockets" for t in negotiate["availableTransports"]), negotiate
        url = urllib.parse.urlparse(GATEWAY_URL)
        path = "/hubs/customer?" + urllib.parse.urlencode({"id": negotiate["connectionToken"], "access_token": token})
        self._socket = socket.create_connection((url.hostname, url.port or 80), timeout=15)
        self._send_lock = threading.Lock()
        self._events: list[tuple[str, dict]] = []
        self._changed = threading.Condition()
        self._closed = threading.Event()
        self._buffer = ""

        key = base64.b64encode(os.urandom(16)).decode()
        self._socket.sendall((f"GET {path} HTTP/1.1\r\nHost: {url.netloc}\r\nUpgrade: websocket\r\n"
                              f"Connection: Upgrade\r\nSec-WebSocket-Key: {key}\r\nSec-WebSocket-Version: 13\r\n\r\n").encode())
        head = b""
        while b"\r\n\r\n" not in head:
            chunk = self._socket.recv(1)
            assert chunk, "connection closed during the WebSocket upgrade"
            head += chunk
        lines = head.decode("latin-1").split("\r\n")
        assert lines[0].split(" ")[1] == "101", f"WebSocket upgrade refused: {lines[0]}"
        accept = base64.b64encode(hashlib.sha1((key + WEBSOCKET_GUID).encode()).digest()).decode()
        assert any(line.lower() == f"sec-websocket-accept: {accept.lower()}" for line in lines), lines

        self._send_text(json.dumps({"protocol": "json", "version": 1}) + RECORD_SEPARATOR)
        handshake, *early = self._read_records()
        assert handshake == {}, f"SignalR handshake failed: {handshake}"
        self._socket.settimeout(None)
        self._collect(early)
        threading.Thread(target=self._read_loop, daemon=True).start()
        threading.Thread(target=self._ping_loop, daemon=True).start()

    @property
    def events(self) -> list[tuple[str, dict]]:
        with self._changed:
            return list(self._events)

    def wait(self, target: str, predicate: Callable[[dict], bool] = lambda _: True, timeout: float = 0) -> dict | None:
        """The first event of the target that matches (already received or arriving within timeout), or None."""
        deadline = time.monotonic() + timeout
        with self._changed:
            while True:
                for name, argument in self._events:
                    if name == target and predicate(argument):
                        return argument
                remaining = deadline - time.monotonic()
                if remaining <= 0 or self._closed.is_set():
                    return None
                self._changed.wait(remaining)

    def close(self) -> None:
        if not self._closed.is_set():
            self._closed.set()
            try:
                self._send_frame(0x8, b"\x03\xe8")  # 1000 normal closure
                self._socket.shutdown(socket.SHUT_RDWR)
            except OSError:
                pass
        self._socket.close()

    def _recv_exact(self, size: int) -> bytes:
        data = b""
        while len(data) < size:
            chunk = self._socket.recv(size - len(data))
            if not chunk:
                raise ConnectionError("hub connection closed")
            data += chunk
        return data

    def _send_frame(self, opcode: int, payload: bytes) -> None:
        """Client frames are masked (RFC 6455, 5.3)."""
        mask = os.urandom(4)
        size = len(payload)
        header = bytes([0x80 | opcode])
        if size < 126:
            header += bytes([0x80 | size])
        elif size < 65536:
            header += bytes([0x80 | 126]) + size.to_bytes(2, "big")
        else:
            header += bytes([0x80 | 127]) + size.to_bytes(8, "big")
        masked = bytes(b ^ mask[i % 4] for i, b in enumerate(payload))
        with self._send_lock:
            self._socket.sendall(header + mask + masked)

    def _send_text(self, text: str) -> None:
        self._send_frame(0x1, text.encode())

    def _read_message(self) -> str | None:
        """The next text message (fragments joined); None when the server closes."""
        parts = b""
        while True:
            first, second = self._recv_exact(2)
            opcode, size = first & 0x0F, second & 0x7F
            if size == 126:
                size = int.from_bytes(self._recv_exact(2), "big")
            elif size == 127:
                size = int.from_bytes(self._recv_exact(8), "big")
            payload = self._recv_exact(size)
            if opcode == 0x8:
                return None
            if opcode == 0x9:
                self._send_frame(0xA, payload)
                continue
            if opcode == 0xA:
                continue
            parts += payload
            if first & 0x80:
                return parts.decode()

    def _read_records(self) -> list[dict]:
        """Whole SignalR messages of the next text message(s); a record may span WebSocket messages."""
        while RECORD_SEPARATOR not in self._buffer:
            message = self._read_message()
            if message is None:
                return []
            self._buffer += message
        *records, self._buffer = self._buffer.split(RECORD_SEPARATOR)
        return [json.loads(record) for record in records]

    def _read_loop(self) -> None:
        try:
            while not self._closed.is_set():
                records = self._read_records()
                if not records or not self._collect(records):
                    break
        except (OSError, ConnectionError, ValueError):
            pass
        finally:
            self._closed.set()
            with self._changed:
                self._changed.notify_all()

    def _collect(self, records: list[dict]) -> bool:
        """Keeps the invocations; False when the server closes the connection (message type 7)."""
        for record in records:
            if record.get("type") == 1:
                with self._changed:
                    self._events.append((record["target"], record["arguments"][0]))
                    self._changed.notify_all()
            elif record.get("type") == 7:
                return False
        return True

    def _ping_loop(self) -> None:
        while not self._closed.wait(10):
            try:
                self._send_text(json.dumps({"type": 6}) + RECORD_SEPARATOR)
            except OSError:
                return
